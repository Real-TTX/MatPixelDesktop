using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using MatDesktop;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Core.Models;
using Microsoft.Extensions.Logging;

namespace MatPixelDesktop;

/// <summary>One MatPixel per person. It ends with its window, unless the person wants it to stay in the tray.</summary>
public sealed class App : Application
{
    public const string ProductName = "MatPixel", Accent = "#ff5470", OnAccent = "#2b0710";
    /// <summary>Sent by a setup to the running program.</summary>
    private const string Exit = "--exit";
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private MatPixelApp? _core;
    private Updater? _updater;
    private MainWindow? _window;
    private MatSingleInstance? _instance;
    private Tray? _tray;
    private bool _isEnding;

    public App() => Name = ProductName;

    public static string Version { get; } = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    /// <summary>Without the day of the build: the foot of the menu has no room for it, About has all of it.</summary>
    public static string ShortVersion { get; } = System.Text.RegularExpressions.Regex.Replace(Version, @"-\d{8}$", "");

    public static string Channel { get; } = Metadata("MatPixelChannel") ?? "local";

    public static int Build { get; } = int.TryParse(Metadata("MatPixelBuildNumber"), out var build) ? build : 0;

    private static string? Metadata(string key) => Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(item => item.Key == key)?.Value;

    /// <summary>False while MatPixel runs from a folder of the developer: then there is nothing to update.</summary>
    public static bool IsInstalled => OperatingSystem.IsWindows() ? InstallationFor(AppPaths.Find()).IsThis(Environment.ProcessPath) : LinuxApp.Current is not null || Updates.BundleOf(Environment.ProcessPath) is not null;

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static Installation InstallationFor(AppPaths paths) => new(InstallPlaces.Default, Version, () =>
    {
        using var running = new MatSingleInstance(ProductName, paths.IsSeparate ? paths.DataFolder : null);
        return running.Knock([Exit], TimeSpan.FromSeconds(5));
    });

    /// <summary>The published program is its own setup: started from anywhere else than its folder it installs itself.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool RunSetup(string[] args, AppPaths paths, Action<int> end)
    {
        var installation = InstallationFor(paths);
        var (isUninstall, isConfigure) = (args.Contains(Installation.Uninstall), args.Contains(Installation.Configure));
        var isQuiet = isConfigure || args.Contains(Installation.Quiet) || args.Contains(Installation.Update);
#if SINGLE_FILE
        var isSetup = isUninstall || isQuiet || !installation.IsThis(Environment.ProcessPath);
#else
        var isSetup = false;
#endif
        if (!isSetup) return false;
        var settings = new JsonFile<AppSettings>(paths.SettingsFile);
        UseLanguage(settings.Read().Language);
        if (!isQuiet)
        {
            Setup.SetupWindow.Show(installation, paths, settings, isUninstall, () => end(0));
            return true;
        }
        void Note(string text)
        {
            Directory.CreateDirectory(paths.LogFolder);
            File.AppendAllText(Path.Combine(paths.LogFolder, "setup.log"), $"{DateTime.Now:s} {text}\n");
        }
        try
        {
            if (isUninstall) installation.Remove(null, _ => { });
            else
            {
                var choices = InstallChoices.Parse(args);
                if (isConfigure) installation.Apply(choices, settings);
                else installation.Install(Environment.ProcessPath!, choices, settings, _ => { });
                if (args.Contains(Installation.Start)) installation.StartInstalled();
            }
            end(0);
        }
        catch (FormatException exception)
        {
            Note(exception.Message);
            end(2);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException or System.ComponentModel.Win32Exception)
        {
            Note(exception.ToString());
            end(1);
        }
        return true;
    }

    public override void Initialize()
    {
        MatTheme.Install(this, new MatThemeOptions(Accent, OnAccent) { Icon = Ui.AppIcon });
        MatAppMenu.Install(this, ProductName, about: () => ShowWindow().ShowInfo(), settings: () => ShowWindow().ShowPlace(MainWindow.Place.Settings), quit: Quit);
    }

    private static System.Globalization.CultureInfo? _system;

    /// <summary>Before the first text is made.</summary>
    public static void UseLanguage(string setting)
    {
        // Apply replaces it.
        _system ??= System.Globalization.CultureInfo.CurrentCulture;
        MatLanguage.Apply(setting.Length > 0 ? setting : null);
        Ui.Formats = Ui.FormatsFor(MatLanguage.Code, _system);
        CoreLanguage.IsGerman = MatLanguage.IsGerman;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        _desktop = desktop;
        var paths = AppPaths.Find();
        var args = desktop.Args ?? [];
        if (OperatingSystem.IsWindows() && RunSetup(args, paths, code => Ui.Post(() => desktop.Shutdown(code)))) return;
        var files = FilesOf(args);
        _instance = new MatSingleInstance(ProductName, paths.IsSeparate ? paths.DataFolder : null);
        // The other one has another folder at work: it needs the whole path.
        if (!_instance.TryClaim([.. args.Where(item => item.StartsWith("--", StringComparison.Ordinal)), .. files]) || args.Contains(Exit))
        {
            Ui.Post(() => desktop.Shutdown());
            return;
        }
        _instance.SecondStart += (_, second) => Ui.Post(() =>
        {
            if (second.Contains(Exit)) Quit();
            else if (!second.Contains(Autostart.Argument)) _ = ShowWindow().OpenAsync(FilesOf(second));
        });

        _core = new MatPixelApp(paths, Version);
        // The sign-in MatLauncher leaves is for the installed MatPixel.
        if (!paths.IsSeparate) _ = _core.Connections.TakeHandoverAsync();
        var settings = _core.Settings.Read();
        UseLanguage(settings.Language);
        UseTheme(settings.Theme);
        _core.LogFor<App>().LogInformation("MatPixel {Version} has started", Version);
        _updater = new Updater(_core);
        // Windows only: "Quit" in the Dock of a Mac asks the same way, and there the script of an update outlives MatPixel.
        if (OperatingSystem.IsWindows()) desktop.ShutdownRequested += (_, _) => _updater.IsSessionEnding = true;
        _updater.Changed += () => _tray?.ShowUpdate(_updater.Found is not null);
        // The Finder and the Dock give files by an event. macOS sends the same one for the files of the command line.
        if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable) activatable.Activated += OnActivated;
        ApplyTray();
        if (args.Contains(Autostart.Argument) && settings.MinimizesToTray) ShowInDock(false);
        else _ = ShowWindow().OpenAsync(OperatingSystem.IsMacOS() ? [] : files);
    }

    private static string[] FilesOf(IEnumerable<string> args) => [.. args.Where(item => !item.StartsWith('-') && item.Length > 0).Select(Path.GetFullPath)];

    private void OnActivated(object? sender, ActivatedEventArgs e)
    {
        if (e is FileActivatedEventArgs opened) _ = ShowWindow().OpenAsync([.. opened.Files.Select(file => file.TryGetLocalPath()).OfType<string>()]);
        else if (e.Kind == ActivationKind.Reopen) ShowWindow();
    }

    public static void UseTheme(string theme) => MatTheme.SetAppearance(theme switch { "light" => MatAppearance.Light, "dark" => MatAppearance.Dark, _ => MatAppearance.System });

    // ---------------------------------------------------------------------------------------- the window and the tray

    internal MainWindow ShowWindow()
    {
        if (_window is null)
        {
            _window = new MainWindow(_core!, _updater!);
            _window.Closed += (_, _) => _ = EndAsync();
        }
        ShowInDock(true);
        _window.BringToFront();
        return _window;
    }

    /// <summary>The window is gone, but MatPixel stays.</summary>
    internal void OnHidden() => ShowInDock(false);

    private void ShowInDock(bool isShown)
    {
        if (OperatingSystem.IsMacOS() && _desktop is not null) Mac.ShowInDock(isShown);
    }

    /// <summary>As the setting says.</summary>
    internal void ApplyTray()
    {
        if (_core is null || _core.Settings.Read().MinimizesToTray is var isWanted && isWanted == _tray is not null) return;
        _tray?.Dispose();
        _tray = isWanted ? new Tray(this, _core) : null;
    }

    /// <summary>Ends MatPixel, also when it would stay in the tray.</summary>
    internal void Quit()
    {
        _core?.LogFor<App>().LogInformation("MatPixel is asked to end");
        if (_window is null) _ = EndAsync();
        else _window.Quit();
    }

    private async Task EndAsync()
    {
        if (_isEnding) return;
        _isEnding = true;
        _core?.LogFor<App>().LogInformation("MatPixel ends");
        _tray?.Dispose();
        _updater?.InstallAtEnd();
        _updater?.Dispose();
        if (_core is not null) await _core.DisposeAsync();
        _instance?.Dispose();
        _desktop?.Shutdown();
    }
}
