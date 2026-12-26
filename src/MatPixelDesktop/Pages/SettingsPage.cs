using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using MatDesktop;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Pages;

internal sealed class SettingsPage : Page
{
    private readonly ContentControl _connections = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    /// <summary>Filled from the system every time the page is shown: somebody may have changed it there.</summary>
    private readonly Panel _start = new();

    public SettingsPage(MainWindow window) : base(window, T("Einstellungen", "Settings"))
    {
        var settings = window.Core.Settings.Read();
        var language = new MatLanguageRow { ShowLine = false };
        language.Show(settings.Language.Length > 0 ? settings.Language : null);
        language.LanguageChanged += (_, value) => window.Core.Settings.Update(item => item with { Language = value ?? "" });
        language.RestartRequested += (_, _) => { if (MatRestart.Start()) window.Quit(); };
        string[] themes = ["system", "light", "dark"];
        var theme = new ComboBox { ItemsSource = new[] { T("Wie das System", "Same as the system"), T("Hell", "Light"), T("Dunkel", "Dark") }, SelectedIndex = Math.Max(0, Array.IndexOf(themes, settings.Theme)), MinWidth = 180 }.Named(T("Erscheinungsbild", "Appearance"));
        theme.SelectionChanged += (_, _) => window.UseTheme(themes[theme.SelectedIndex]);
        var body = new StackPanel
        {
            Spacing = 16,
            Children =
            {
                Section(T("Aussehen", "Look"), isFirst: true), Rows(new MatSettingRow { Title = T("Erscheinungsbild", "Appearance"), Description = T("Gilt auch im Editor.", "Also in the editor."), Content = theme }), Ui.Card(language),
                Section(T("Verbindungen", "Connections")), _connections,
                Section(T("Programm", "Program")), _start
            }
        };
        if (LauncherLink.IsManaged)
            body.Children.Add(Rows(new MatSettingRow { Title = "Updates", Description = T("MatLauncher hält MatPixel aktuell.", "MatLauncher keeps MatPixel up to date."), Content = Ui.Button("external", T("Im MatLauncher zeigen", "Show in MatLauncher"), () => LauncherLink.ShowInLauncher()) }));
        else if (Updater.CanUpdate) body.Children.Add(Rows(UpdateRows(window.Updater)));
        Frame.Body = MatPage.FormBody(body);
    }

    public override void Refresh()
    {
        ShowConnections();
        _start.Children.Clear();
        _start.Children.Add(Rows([.. StartRows()]));
    }

    // ---------------------------------------------------------------------------------------- folders

    private void ShowConnections()
    {
        var rows = Window.Core.Folders.Select(folder =>
        {
            var row = new MatSettingRow
            {
                Title = folder.Name, Description = folder.Path,
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Ui.IconButton("folder-open", T("Öffnen", "Open"), () => Ui.OpenExternal(folder.Path)), Ui.Button("x", T("Trennen", "Disconnect"), () => { Window.Core.Disconnect(folder.Path); ShowConnections(); }) } }
            };
            _ = CheckAsync(folder, row);
            return row;
        }).ToList();
        rows.Add(new MatSettingRow { Title = T("NAS oder Ordner", "NAS or folder"), Description = T("Die neuesten Bilder darin stehen auf der Startseite.", "The newest pictures in it are on the start page."), Content = Ui.Button("plug", T("Verbinden", "Connect"), () => _ = ConnectAsync(), isPrimary: rows.Count == 0) });
        _connections.Content = Rows([.. rows]);
    }

    private static async Task CheckAsync(PictureFolder folder, MatSettingRow row)
    {
        var kind = await Task.Run(() => folder.IsOnNas) ? "NAS" : T("Ordner", "Folder");
        row.Description = $"{kind} · {folder.Path}";
        try { await folder.NewestAsync(1); }
        catch (HostProblem problem) { row.Description = $"{(problem.Code == HostProblem.Gone ? T("Diesen Ordner gibt es nicht mehr.", "This folder is no longer there.") : problem.Text)} {folder.Path}"; }
    }

    private Task ConnectAsync() => TryAsync(async () =>
    {
        var picked = await Window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = T("NAS oder Ordner verbinden", "Connect a NAS or folder") });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is not { } folder) return;
        if (Window.Core.Connect(folder)) ShowConnections();
        else Say(T("Dieser Ordner ist schon verbunden.", "This folder is connected already."), MatInfoSeverity.Info);
    });

    // ---------------------------------------------------------------------------------------- the program

    private IEnumerable<MatSettingRow> StartRows()
    {
        var core = Window.Core;
        // A program of the developer must not become the one that starts or that opens the files.
        if (App.IsInstalled && !core.Paths.IsSeparate)
        {
            var (autostart, program) = (new Autostart(), Environment.ProcessPath!);
            yield return new MatSettingRow { Title = MatSetupOption.Autostart().Title, Content = Ui.Switch(autostart.IsOn, isOn => _ = TryAsync(() => Task.Run(() => autostart.Set(isOn, program)))) };
            if (OperatingSystem.IsWindows()) yield return FilesRow(program);
        }
        yield return new MatSettingRow
        {
            Title = Tray.Title, Description = Tray.Description, Content = Ui.Switch(core.Settings.Read().MinimizesToTray, isOn =>
            {
                core.Settings.Update(item => item with { MinimizesToTray = isOn });
                (Avalonia.Application.Current as App)?.ApplyTray();
            })
        };
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private MatSettingRow FilesRow(string program)
    {
        var files = new Core.Platform.FileAssociations();
        return new MatSettingRow { Title = T("MatPixel-Dateien öffnen", "Open MatPixel files"), Description = T("Ein Doppelklick auf .matpixel öffnet das Bild hier.", "A double click on .matpixel opens the picture here."), Content = Ui.Switch(files.IsOn, isOn => _ = TryAsync(() => Task.Run(() => files.Set(program, isOn)))) };
    }

    private MatSettingRow[] UpdateRows(Updater updater)
    {
        var state = new MatSettingRow { Title = App.Version };
        void Show(string text)
        {
            state.Description = text;
            state.Content = updater.Found is { } found
                ? Ui.Button("download", F("{0} installieren", "Install {0}", found.Version), () => _ = InstallAsync(), isPrimary: true)
                : Ui.Button("refresh", T("Nach Updates suchen", "Look for updates"), () => _ = CheckAsync());
        }
        Task CheckAsync() => TryAsync(async () => Show(await updater.CheckAsync() ? T("Es gibt eine neue Version.", "There is a new version.") : T("MatPixel ist aktuell.", "MatPixel is up to date.")));
        Task InstallAsync() => TryAsync(async () =>
        {
            state.Description = T("Wird geladen, danach startet MatPixel neu …", "Loading, then MatPixel starts again …");
            state.Content = null;
            try
            {
                if (!await updater.LoadAsync()) return;
                updater.Install();
                Window.Quit();
            }
            catch
            {
                Show("");
                throw;
            }
        });
        Show(updater.Found is null ? "" : T("Es gibt eine neue Version.", "There is a new version."));
        return
        [
            new MatSettingRow { Title = MatSetupOption.AutomaticUpdates().Title, Description = T("Beim Beenden, nie während der Arbeit.", "When MatPixel closes, never while you work."), Content = Ui.Switch(Window.Core.Settings.Read().UpdatesItself, isOn => Window.Core.Settings.Update(item => item with { UpdatesItself = isOn })) },
            state
        ];
    }
}
