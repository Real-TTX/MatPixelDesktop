using System.Diagnostics;
using System.Runtime.Versioning;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Platform;
using Microsoft.Win32;

namespace MatPixelDesktop.Core.Business;

/// <summary>Where things go. Tests have places of their own.</summary>
[SupportedOSPlatform("windows")]
public sealed record InstallPlaces(string ProgramFolder, string StartMenu, string Desktop, string UninstallKey, Autostart Autostart, FileAssociations Files)
{
    public static InstallPlaces Default { get; } = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "MatPixel"),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MatPixel", new Autostart(), new FileAssociations());
}

/// <summary>The Windows installation for one user, without administrator rights: a folder with one file, a shortcut and the entry in "Installed apps".</summary>
[SupportedOSPlatform("windows")]
public sealed class Installation(InstallPlaces places, string version, Func<bool> askToEnd)
{
    public const string Uninstall = "--uninstall", Quiet = "--quiet", Update = "--update", Configure = "--configure", Start = "--start";

    public string ProgramFolder => places.ProgramFolder;
    public string Executable => Path.Combine(places.ProgramFolder, "MatPixel.exe");
    private string StartMenuLink => Path.Combine(places.StartMenu, "MatPixel.lnk");
    private string DesktopLink => Path.Combine(places.Desktop, "MatPixel.lnk");

    public string? InstalledVersion
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(places.UninstallKey);
            return File.Exists(Executable) ? key?.GetValue("DisplayVersion") as string : null;
        }
    }

    public bool IsThis(string? path) => path is not null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(Executable), StringComparison.OrdinalIgnoreCase);

    /// <param name="settings">Of the person: automatic updates and the tray are written there.</param>
    public void Install(string source, InstallChoices given, JsonFile<AppSettings> settings, Action<string> log)
    {
        var isUpdate = InstalledVersion is not null;
        var choices = isUpdate ? given : given.Over(InstallChoices.Defaults);
        EndRunning(log);
        Directory.CreateDirectory(places.ProgramFolder);
        if (!IsThis(source)) Retry(() => File.Copy(source, Executable, overwrite: true));
        log(T("Programm kopiert", "Program copied"));
        Link(StartMenuLink);
        if (File.Exists(DesktopLink)) Link(DesktopLink);
        log(T("Verknüpfungen angelegt", "Shortcuts created"));
        // An update brings them up to date and takes nothing back that somebody has changed.
        places.Files.Set(Executable, choices.OwnFiles ?? places.Files.IsOn);
        log(T("„Öffnen mit“ eingerichtet", "“Open with” set up"));
        Apply(choices, settings);
        using var key = Registry.CurrentUser.CreateSubKey(places.UninstallKey);
        foreach (var (name, value) in new Dictionary<string, object>
        {
            ["DisplayName"] = "MatPixel", ["DisplayVersion"] = version, ["Publisher"] = "Matthias Schmoldt", ["DisplayIcon"] = Executable + ",0", ["InstallLocation"] = places.ProgramFolder,
            ["UninstallString"] = $"\"{Executable}\" {Uninstall}", ["QuietUninstallString"] = $"\"{Executable}\" {Uninstall} {Quiet}", ["URLInfoAbout"] = "https://github.com/Real-TTX/MatPixelDesktop",
            ["NoModify"] = 1, ["NoRepair"] = 1, ["EstimatedSize"] = (int)(new FileInfo(Executable).Length / 1024), ["InstallDate"] = DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)
        }) key.SetValue(name, value);
        log(isUpdate ? T("Update abgeschlossen", "Update finished") : T("Installation abgeschlossen", "Installation finished"));
    }

    /// <summary>Makes the choices so for the installed program; what is null stays as it is.</summary>
    public void Apply(InstallChoices choices, JsonFile<AppSettings> settings)
    {
        if (choices.DesktopShortcut is { } hasLink)
        {
            if (hasLink) Link(DesktopLink);
            else File.Delete(DesktopLink);
        }
        if (choices.Autostart is { } starts) places.Autostart.Set(starts, Executable);
        if (choices.OwnFiles is { } isOwn) places.Files.Set(Executable, isOwn);
        if (choices.AutomaticUpdates is not null || choices.MinimizeToTray is not null)
            settings.Update(item => item with { UpdatesItself = choices.AutomaticUpdates ?? item.UpdatesItself, MinimizesToTray = choices.MinimizeToTray ?? item.MinimizesToTray });
    }

    /// <summary>The pictures always stay. With <paramref name="data"/> the settings of this computer go as well, and with them what the editor has kept of unsaved pictures.</summary>
    public void Remove(AppPaths? data, Action<string> log)
    {
        EndRunning(log);
        File.Delete(StartMenuLink);
        File.Delete(DesktopLink);
        places.Files.Remove();
        places.Autostart.Set(false, Executable);
        log(T("Verknüpfungen entfernt", "Shortcuts removed"));
        if (data is not null)
        {
            Retry(() => Directory.Delete(data.DataFolder, recursive: true));
            log(T("Einstellungen gelöscht", "Settings deleted"));
        }
        Registry.CurrentUser.DeleteSubKeyTree(places.UninstallKey, throwOnMissingSubKey: false);
        // A program cannot delete its own file while it runs.
        if (IsThis(Environment.ProcessPath)) Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"{places.ProgramFolder}\"") { CreateNoWindow = true, UseShellExecute = false })?.Dispose();
        else if (Directory.Exists(places.ProgramFolder)) Retry(() => Directory.Delete(places.ProgramFolder, recursive: true));
        log(T("Programm entfernt", "Program removed"));
    }

    public void StartInstalled(string arguments = "") => Process.Start(new ProcessStartInfo(Executable, arguments) { UseShellExecute = false, WorkingDirectory = places.ProgramFolder })?.Dispose();

    private void Link(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ShellLink.Write(path, Executable, places.ProgramFolder, T("Bilder bearbeiten, mit Ebenen", "Edit pictures, with layers"), Executable);
    }

    /// <summary>Asks the running MatPixel to end and only then ends it by force. The open pictures wait in the browser of the editor.</summary>
    private void EndRunning(Action<string> log)
    {
        var running = Process.GetProcessesByName("MatPixel").Where(process => process.Id != Environment.ProcessId && IsThis(FileOf(process))).ToList();
        if (running.Count == 0) return;
        log(T("Laufendes MatPixel wird beendet", "Closing the running MatPixel"));
        var isAsked = askToEnd();
        foreach (var process in running)
        {
            using (process)
            {
                // One that does not answer may just be ending: an update starts when the window closes.
                if (process.WaitForExit(TimeSpan.FromSeconds(isAsked ? 20 : 5))) continue;
                try { process.Kill(); process.WaitForExit(TimeSpan.FromSeconds(10)); }
                catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
    }

    private static string? FileOf(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    /// <summary>Virus scanners hold a file for a moment after its program has ended.</summary>
    private static void Retry(Action work)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { work(); return; }
            catch (DirectoryNotFoundException) { return; }
            catch (Exception exception) when (attempt < 10 && exception is IOException or UnauthorizedAccessException && attempt < 10) { Thread.Sleep(500); }
        }
    }
}
