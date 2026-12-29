using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MatDesktop;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Controls;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Imaging;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Storage;
using MatPixelDesktop.Dialogs;
using MatPixelDesktop.Pages;
using Microsoft.Extensions.Logging;

namespace MatPixelDesktop;

/// <summary>The start page, the connections and the settings with their menu, or the editor, which then has the whole window.</summary>
internal sealed class MainWindow : MatWindow
{
    public enum Place { Start, Editor, Connections, Settings }

    /// <summary>Narrower than this the editor needs the room of the name.</summary>
    private const double RoomForName = 1180;
    /// <summary>Narrower than this colour and layers come by a button.</summary>
    private const double RoomForSide = 1100;
    /// <summary>How long the editor may take to put its pictures away.</summary>
    internal static TimeSpan CloseTime { get; set; } = TimeSpan.FromSeconds(10);
    /// <summary>After so long the editor has brought back what it can.</summary>
    internal static TimeSpan RestoreTime { get; set; } = TimeSpan.FromSeconds(20);

    private readonly MatNav _nav = new() { AppName = App.ProductName, Version = App.ShortVersion, Channel = App.Channel };
    private readonly MatTitleBar _bar = new() { AppName = App.ProductName, Logo = Ui.Logo, WordMark = Ui.WordMark() };
    private readonly Dictionary<Place, MatNavItem> _items;
    private readonly Dictionary<Place, Page> _kept = [];
    private readonly ContentControl _pageHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly EditorHead _head;
    private readonly MenuBar _menuBar;
    private readonly EditorTools _tools;
    private readonly FormDialogs _dialogs;
    private readonly EditorView _editor;
    private readonly Task _isReady;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _restored = new() { Interval = RestoreTime };
    private EditorState _state = new();
    private Place _place = Place.Start;
    private bool _isQuitting, _isClosed, _isAskedAboutStuck;

    public MainWindow(MatPixelApp core, Updater updater)
    {
        (Core, Updater) = (core, updater);
        (Title, MinWidth, MinHeight) = (App.ProductName, 920, 560);
        var saved = core.Settings.Read();
        RestorePlacement(saved.Window is { } place ? new MatWindowPlacement(place.X, place.Y, place.Width, place.Height, Enum.TryParse<MatWindowMode>(place.Mode, out var mode) ? mode : MatWindowMode.Normal) : new MatWindowPlacement(null, null, 1360, 860), new Size(1360, 860));
        PlacementChanged += (_, now) => core.Settings.Update(settings => settings with { Window = new WindowPlace(now.X, now.Y, now.Width, now.Height, now.Mode.ToString()) });
        UseOwnTitleBar();
        if (OperatingSystem.IsMacOS()) Opened += WatchTitleBar;

        _items = new()
        {
            [Place.Start] = new MatNavItem("home", T("Start", "Start")),
            [Place.Editor] = new MatNavItem("image", T("Offene Bilder", "Open pictures")),
            [Place.Connections] = new MatNavItem("plug", T("Verbindungen", "Connections")),
            [Place.Settings] = new MatNavItem("settings", T("Einstellungen", "Settings"))
        };
        _nav.Items.Add(_items[Place.Start]);
        _nav.Items.Add(_items[Place.Connections]);
        _nav.Settings = _items[Place.Settings];
        _nav.TitleBar = _bar;
        _nav.IsFolded = saved.IsMenuFolded;
        _nav.ItemInvoked += (_, item) => ShowPlace(_items.First(pair => pair.Value == item).Key);
        _nav.AboutRequested += (_, _) => ShowInfo();
        _nav.UpdateRequested += (_, _) => ShowPlace(Place.Settings);
        _nav.FoldChanged += (_, isFolded) => core.Settings.Update(settings => settings with { IsMenuFolded = isFolded });
        updater.Changed += () => _nav.UpdateVersion = updater.Found?.Version;

        Sprites.Add(core.Web);
        _head = new EditorHead(() => ShowPlace(Place.Start), id => core.Editor.Run(id), (picture, isClosing) =>
        {
            if (isClosing) core.Editor.ClosePicture(picture);
            else core.Editor.Choose(picture);
        });
        _head.Done += GiveKeysBack;
        _menuBar = new MenuBar(this, () => IsEditing, id => core.Editor.Run(id));
        var orders = new ToolOrders((name, data) => core.Editor.Order(name, data));
        _tools = new EditorTools(orders, id => core.Editor.Run(id));
        // A question belongs to the editor: it waits while the window shows something else or is hidden.
        _dialogs = new FormDialogs(this, orders, () => IsEditing && IsVisible && !_isClosed);
        _tools.Side.Width = SideColumn.Fit(saved.SideWidth);
        _tools.Side.WidthChosen += width => core.Settings.Update(settings => settings with { SideWidth = width });
        _tools.KeysChanged += () =>
        {
            _menuBar.IsTyping = _tools.IsTyping;
            GiveKeysBack();
        };
        // Above the title bar and not in it: its empty parts still move the window.
        var top = new Panel { Children = { _bar, _head } };
        // A click there takes the keys from the page.
        foreach (var part in new Control[] { top, _tools.Options, _tools.Column, _tools.Side })
        {
            part.PointerPressed += (_, _) => GiveKeysBack();
            part.AddHandler(PointerPressedEvent, (_, e) => _tools.LeaveCurve(e.Source), RoutingStrategies.Tunnel);
            part.AddHandler(PointerReleasedEvent, (_, _) => GiveKeysBack(), RoutingStrategies.Bubble, handledEventsToo: true);
        }
        Activated += (_, _) => GiveKeysBack();

        _editor = new EditorView(new BrowserOptions(Path.Combine(core.Paths.DataFolder, "browser"), core.Paths.IsSeparate, core.Web.Folder is not null), () => core.Editor.Address) { IsVisible = false, PageTheme = saved.Theme, OpensMenu = OpenMenu };
        // The page that comes knows nothing yet: nobody has closed the pictures.
        _editor.Reloading += () =>
        {
            _state = new EditorState();
            ForgetHead(isComing: true);
        };
        _editor.GivenUp += () => ForgetHead(isComing: false);
        _editor.Stuck += () => _ = AskAboutStuckAsync();
        var content = new Panel { Children = { _pageHost, _editor } }.Use(BackgroundProperty, "Mat.Surface");
        Grid.SetColumn(_tools.Column, 1);
        Grid.SetColumn(content, 2);
        Grid.SetColumn(_tools.Side, 3);
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), Children = { _nav, _tools.Column, content, _tools.Side } };
        Grid.SetRow(_tools.Options, 1);
        Grid.SetRow(body, 2);
        Content = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Children = { top, _tools.Options, body } };

        var host = new EditorHost(this);
        _isReady = Task.Run(() => core.StartEditorAsync(host));
        _refresh.Tick += (_, _) => { _refresh.Stop(); Current?.Refresh(); };
        _restored.Tick += (_, _) => { _restored.Stop(); Core.Session = _state; };
        core.Files.RecentChanged += RefreshSoon;
        core.FoldersChanged += RefreshSoon;
        core.Connections.Changed += RefreshSoon;
        ShowPlace(Place.Start);
        // What was open is there again, also after a crash.
        if (core.Session.Pictures > 0) _ = TryAsync(ShowEditorAsync);
    }

    public MatPixelApp Core { get; }
    public Updater Updater { get; }
    public Page? Current => _pageHost.Content as Page;
    public bool IsEditing => _place == Place.Editor;

    private void RefreshSoon() => Ui.Post(() =>
    {
        _refresh.Stop();
        if (!_isClosed) _refresh.Start();
    });

    // ---------------------------------------------------------------------------------------- pages

    public void ShowPlace(Place place)
    {
        if (place == Place.Editor)
        {
            _ = TryAsync(ShowEditorAsync);
            return;
        }
        _place = place;
        if (!_kept.TryGetValue(place, out var page)) page = _kept[place] = place switch { Place.Settings => new SettingsPage(this), Place.Connections => new ConnectionsPage(this), _ => new StartPage(this) };
        _pageHost.Content = page;
        Arrange();
        page.Refresh();
    }

    /// <summary>The page that connects a server, MatCloud or a MatPhoto.</summary>
    /// <param name="address">To connect it again.</param>
    public void ShowConnect(string kind, string? address = null)
    {
        _place = Place.Connections;
        _pageHost.Content = new ConnectPage(this, kind, address);
        Arrange();
    }

    /// <summary>Back to the list; the new one is chosen in it.</summary>
    public void ShowConnected(Connection connection)
    {
        ShowPlace(Place.Connections);
        if (Current is not ConnectionsPage page) return;
        page.Show(connection.Id);
        page.Say(F("{0} ist verbunden.", "{0} is connected.", Core.Connections.Find(connection.Id)?.Name ?? ConnectionsPage.NameOf(connection.Kind)));
    }

    /// <summary>The editor has everything below the title bar, which is the same everywhere (docs/DESKTOP.md of MatDesign: 68 high, logo and name).</summary>
    private void Arrange()
    {
        UseOwnTitleBar();
        (_editor.IsVisible, _head.IsVisible, _pageHost.IsVisible, _nav.IsVisible) = (IsEditing, IsEditing, !IsEditing, !IsEditing);
        _tools.IsEditing = IsEditing;
        _dialogs.Settle();
        ArrangeBrand();
        _nav.Select(_items[_place]);
        _menuBar.Arrange();
        ShowTitle();
    }

    /// <summary>The menu at the left sets it for itself, also while it is hidden: then the bar is not its own.</summary>
    private void ArrangeBrand()
    {
        _nav.TitleBar = IsEditing ? null : _bar;
        if (IsEditing)
        {
            _bar.BrandWidth = EditorHead.BrandWidth;
            _bar.IsNameVisible = _head.IsBesideName = ClientSize.Width >= RoomForName;
        }
        else _nav.ApplyWindowWidth(ClientSize.Width);
    }

    private void WatchTitleBar(object? sender, EventArgs e)
    {
        Opened -= WatchTitleBar;
        Mac.WatchTitleBar(this, () => UseOwnTitleBar());
    }

    private void ShowTitle()
    {
        Title = IsEditing && _state.Name.Length > 0 ? $"{_state.Name} – {App.ProductName}" : App.ProductName;
    }

    public void ShowInfo() => new MatInfoWindow(new MatInfo("MatPixel Desktop", App.Version, App.Channel, MatState.Custom(T("Auf diesem Computer", "On this computer"), "--mat-success", MatStateMark.None),
        T("Bilder mit Ebenen bearbeiten. Sie liegen nur dort, wo du sie speicherst.", "Edit pictures with layers. They are only where you save them."),
        [new MatFact(T("Datenordner", "Data folder"), Core.Paths.DataFolder, IsMono: true), .. Core.Web.Folder is { } folder ? [new MatFact("MATPIXEL_WEB", folder, IsMono: true)] : Array.Empty<MatFact>()])
        { Logo = Ui.Logo, OpenLogFolder = () => Ui.OpenExternal(Core.Paths.LogFolder) }).Show(this);

    // ---------------------------------------------------------------------------------------- to the editor

    public async Task ShowEditorAsync()
    {
        _place = Place.Editor;
        Arrange();
        await _isReady;
        if (!_editor.HasPage) ForgetHead(isComing: true);
        await _editor.StartAsync();
        if (IsEditing) _editor.TakeFocus();
    }

    public Task NewAsync() => TryAsync(async () =>
    {
        await ShowEditorAsync();
        if (_editor.HasPage) Core.Editor.New();
    });

    /// <summary>The Open dialog of the editor at a place.</summary>
    public Task BrowseAsync(string place) => TryAsync(async () =>
    {
        await ShowEditorAsync();
        if (_editor.HasPage) Core.Editor.Browse(place);
    });

    public Task PasteAsync() => TryAsync(async () =>
    {
        if (!HasPictureOnClipboard)
        {
            Current?.Say(T("In der Zwischenablage ist kein Bild.", "There is no picture on the clipboard."), MatInfoSeverity.Info);
            return;
        }
        await ShowEditorAsync();
        if (_editor.HasPage) Core.Editor.Paste();
    });

    /// <summary>Files of the start page, the command line, the Finder or the mouse. What cannot be opened the start page says.</summary>
    public Task OpenAsync(IReadOnlyList<string> paths) => OpenAsync([.. paths.Select(path => (Path.GetFileName(path), (Func<Task<PictureFile>>)(() => Core.Files.OpenAsync(path))))]);

    /// <summary>A file the start page knows, also one of a connection.</summary>
    public Task OpenKnownAsync(KnownFile file) => OpenAsync([(file.Name, () => Core.Files.OpenKnownAsync(file.Id))]);

    private Task OpenAsync(IReadOnlyList<(string Name, Func<Task<PictureFile>> Open)> wanted) => TryAsync(async () =>
    {
        if (wanted.Count == 0) return;
        await _isReady;
        var (files, problems) = (new List<PictureFile>(), new List<(string Name, HostProblem Problem)>());
        foreach (var (name, open) in wanted)
        {
            try { files.Add(await Task.Run(open)); }
            catch (HostProblem problem) { problems.Add((name, problem)); }
        }
        if (files.Count > 0)
        {
            await ShowEditorAsync();
            if (_editor.HasPage) Core.Editor.Open(files);
        }
        if (problems.Count == 0) return;
        var text = $"{problems[0].Name}: {problems[0].Problem.Text}";
        if (files.Count > 0) await Dialog.TellAsync(this, T("Nicht alles ließ sich öffnen", "Not everything could be opened"), text);
        else
        {
            ShowPlace(Place.Start);
            Current?.Say(text, MatInfoSeverity.Error);
        }
    });

    /// <param name="folder">Where the dialog begins; else where the last one ended.</param>
    public Task PickToOpenAsync(string? folder = null) => TryAsync(async () => await OpenAsync(await PickAsync(T("Bild öffnen", "Open picture"), isMultiple: true, folder)));

    /// <summary>Runs what a button does; what goes wrong is said on the start page.</summary>
    private async Task TryAsync(Func<Task> work)
    {
        Current?.Say(null);
        try { await work(); }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or HostProblem)
        {
            Core.LogFor<MainWindow>().LogError(exception, "Something did not work");
            if (IsEditing) ShowPlace(Place.Start);
            Current?.Say(exception is HostProblem problem ? problem.Text : exception.Message, MatInfoSeverity.Error);
        }
    }

    // ---------------------------------------------------------------------------------------- from the editor

    public void OnState(EditorState state)
    {
        if (_isClosed) return;
        var before = _state;
        _state = state;
        // An empty editor that has just begun is no reason to forget what was open: it may still be reading it.
        if (state.Pictures > 0 || before.Pictures > 0)
        {
            _restored.Stop();
            Core.Session = state;
        }
        else if (Core.Session.Pictures > 0 && !_restored.IsEnabled) _restored.Start();
        var opened = _items[Place.Editor];
        opened.Badge = state.Pictures > 0 ? state.Pictures : null;
        if (state.Pictures > 0 && !_nav.Items.Contains(opened)) _nav.Items.Insert(1, opened);
        else if (state.Pictures == 0) _nav.Items.Remove(opened);
        ShowTitle();
        if (IsEditing && before.Pictures > 0 && state.Pictures == 0) _ = LeaveWhenEmptyAsync();
    }

    /// <summary>The last picture has been closed. Another one may just be coming.</summary>
    private async Task LeaveWhenEmptyAsync()
    {
        await Task.Delay(400);
        if (IsEditing && _state.Pictures == 0 && !_state.IsBusy) ShowPlace(Place.Start);
    }

    public void OnHead(HeadMenus menus)
    {
        _head.Show(menus);
        _menuBar.Show(menus);
        _tools.Show(menus);
    }

    public void OnHead(HeadState state)
    {
        _head.Show(state);
        _menuBar.Show(state);
        _tools.Show(state);
    }

    public void OnTools(ToolSet tools) => _tools.Show(tools);

    public void OnTools(ToolState state)
    {
        _tools.Show(state);
        _dialogs.Settle();
    }

    public void OnCard(EditorForm? card) => _tools.Show(card);

    public void OnCard(FormState? values) => _tools.Show(values);

    public void OnCard(FormCounts? counts) => _tools.Show(counts);

    public void OnDialogs(FormStack dialogs) => _dialogs.Show(dialogs);

    public void OnDialogs(FormAnswers answers) => _dialogs.Show(answers);

    public void OnSmall(string picture, byte[] png) => _head.Show(picture, png);

    public void OnSide(SideSet side) => _tools.Side.Show(side);

    public void OnSide(LayerState? layers) => _tools.Show(layers);

    public void OnSide(HistoryState history) => _tools.Show(history);

    public void OnSide(Palette palette) => _tools.Side.Show(palette);

    public void OnSideSmall(string name, byte[] png) => _tools.Side.Show(name, png);

    private void ForgetHead(bool isComing)
    {
        _head.Forget(isComing);
        _menuBar.Show((HeadState?)null);
        _tools.Forget();
        _dialogs.Forget();
    }

    public void OnShow(HostPage page)
    {
        if (page == HostPage.About) ShowInfo();
        else ShowPlace(page == HostPage.Settings ? Place.Settings : Place.Start);
    }

    private async Task AskAboutStuckAsync()
    {
        if (_isAskedAboutStuck || _isQuitting) return;
        _isAskedAboutStuck = true;
        try
        {
            if (await Dialog.AskAsync(this, T("Der Editor antwortet nicht", "The editor does not answer"), T("Er rechnet vielleicht noch. Beim Neuladen kommen deine Bilder zurück.", "It may still be working. Your pictures come back when you reload it."), T("Neu laden", "Reload"), T("Warten", "Wait")))
                _editor.Reload();
        }
        finally { _isAskedAboutStuck = false; }
    }

    public void UseTheme(string theme)
    {
        Core.Settings.Update(settings => settings with { Theme = theme });
        App.UseTheme(theme);
        _editor.PageTheme = theme;
        if (_isReady.IsCompletedSuccessfully) Core.Editor.Theme = theme;
    }

    // ---------------------------------------------------------------------------------------- dialogs and the clipboard

    /// <summary>The window on top: what comes next belongs to it.</summary>
    private Window Top => _dialogs.Top ?? this;

    /// <summary>What to open in the editor: of a place, or of this computer. Without a connection the dialog of the system is all it takes.</summary>
    public async Task<IReadOnlyList<PictureFile>> PickPicturesAsync(bool isLayer, string? place)
    {
        var (title, folder) = (isLayer ? T("Als Ebene einfügen", "Insert as a layer") : T("Bild öffnen", "Open picture"), (string?)null);
        if (Core.Connections.All.Count > 0)
        {
            var dialog = new BrowseDialog(Core, title, place) { ShowConnect = ShowConnectLater };
            await dialog.ShowDialog(Top);
            if (!dialog.WantsComputer) return dialog.Files;
            folder = dialog.Folder;
        }
        var files = new List<PictureFile>();
        foreach (var path in await PickAsync(title, isMultiple: true, folder)) files.Add(await Task.Run(() => Core.Files.OpenAsync(path)));
        return files;
    }

    /// <summary>Where a picture goes, and its name; nothing is written yet.</summary>
    public async Task<PictureFile?> PickPlaceAsync(string name, bool isForLink, bool hasComputer)
    {
        var folder = (string?)null;
        if (Core.Connections.All.Any(place => SaveDialog.Fits(place, isForLink)))
        {
            var dialog = new SaveDialog(Core, name, isForLink, hasComputer) { ShowConnect = ShowConnectLater };
            await dialog.ShowDialog(Top);
            if (!dialog.WantsComputer) return dialog.File;
            (name, folder) = (dialog.PictureName, dialog.Folder);
        }
        else if (!hasComputer) return null;
        return await PickToSaveAsync(name, "matpixel", folder) is { } path ? await Core.Files.DescribeNewAsync(path) : null;
    }

    public Task ShareAsync(string file) => new LinkDialog(Core.Files, file).ShowDialog(Top);

    /// <summary>After the dialog that led there has closed.</summary>
    private void ShowConnectLater(string id) => Ui.Post(() =>
    {
        if (Core.Connections.Find(id) is { } place) ShowConnect(place.Connection.Kind, place.Connection.Address);
    });

    public async Task<IReadOnlyList<string>> PickAsync(string title, bool isMultiple, string? folder = null)
    {
        static string[] Patterns(IEnumerable<string> endings) => [.. endings.Select(ending => "*" + ending)];
        var files = await Top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = isMultiple, SuggestedStartLocation = await FolderAsync(folder ?? Core.Settings.Read().LastFolder),
            FileTypeFilter = [new FilePickerFileType(T("Bilder", "Pictures")) { Patterns = Patterns([PictureTypes.Own, .. PictureTypes.Others]), AppleUniformTypeIdentifiers = ["public.image", "info.schmoldt.matpixel.document", "com.adobe.photoshop-image"] }, FilePickerFileTypes.All]
        });
        var paths = files.Select(file => file.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0) Remember(paths[0]);
        return paths;
    }

    /// <param name="folder">Where the dialog begins; else where the last one ended.</param>
    public async Task<string?> PickToSaveAsync(string name, string type, string? folder = null)
    {
        var file = await Top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = T("Speichern unter", "Save as"), SuggestedFileName = name + PictureTypes.Written[type].Ending, DefaultExtension = type, ShowOverwritePrompt = true, SuggestedStartLocation = await FolderAsync(folder ?? Core.Settings.Read().LastFolder),
            FileTypeChoices = [new FilePickerFileType(PictureTypes.Written[type].Name) { Patterns = ["*." + type] }]
        });
        if (file?.TryGetLocalPath() is not { } path) return null;
        Remember(path);
        return path;
    }

    private void Remember(string path)
    {
        if (Path.GetDirectoryName(path) is { } folder) Core.Settings.Update(settings => settings with { LastFolder = folder });
    }

    /// <summary>Null leaves the choice to the system; a NAS that is away must not hold up the dialog.</summary>
    private async Task<IStorageFolder?> FolderAsync(string path)
    {
        if (path.Length == 0) return null;
        try { return await StorageProvider.TryGetFolderFromPathAsync(path).WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (Exception exception) when (exception is TimeoutException or IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private static bool HasPictureOnClipboard =>
#if WINDOWS
        Platform.WindowsClipboard.HasPicture;
#else
        OperatingSystem.IsMacOS() ? Platform.MacClipboard.HasPicture : OperatingSystem.IsLinux() && Platform.LinuxDesk.Read(true).Png is not null;
#endif

    /// <returns>What is left to do on another thread; null when there is no picture.</returns>
    public Func<Task<byte[]?>>? ReadClipboard() =>
#if WINDOWS
        Platform.WindowsClipboard.Read(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);
#else
        OperatingSystem.IsMacOS() ? Platform.MacClipboard.Read()
        : OperatingSystem.IsLinux() && Platform.LinuxDesk.Read(true).Png is { } png ? () => Task.FromResult<byte[]?>(png) : null;
#endif

    public void WriteClipboard(byte[] png, byte[]? dib)
    {
#if WINDOWS
        Platform.WindowsClipboard.Write(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero, png, dib);
#else
        if (OperatingSystem.IsMacOS()) Platform.MacClipboard.Write(png);
        else if (OperatingSystem.IsLinux()) Platform.LinuxDesk.Write(null, png);
#endif
    }

    // ---------------------------------------------------------------------------------------- keys and the end

    /// <summary>While somebody edits the keys belong to the page, unless a menu is open or somebody writes in a field of the window.</summary>
    private void GiveKeysBack() => Dispatcher.UIThread.Post(() =>
    {
        if (IsEditing && !_isClosed && IsActive && !_head.IsOpen && !_tools.HasKeys) _editor.TakeFocus();
    }, DispatcherPriority.Background);

    private bool OpenMenu(char? letter)
    {
        if (!_head.HasMenu(letter)) return false;
        // Later: the browser waits for the answer.
        Ui.Post(() =>
        {
            _editor.GiveFocus();
            _head.OpenMenu(letter);
        });
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // In a field of the window they mean the text.
        if (IsEditing && _tools is { HasKeys: true, IsOnCurve: false }) return;
        // While somebody edits the page has the keys, except for a moment after a click on the title bar.
        if (IsEditing && !e.Handled && _head is { IsReady: true, Menus: { } menus } && EditorKeys.CommandOf(e, menus.Keys) is { } command)
        {
            e.Handled = true;
            Core.Editor.Run(command);
            GiveKeysBack();
        }
        if (e.Handled || IsEditing || !e.KeyModifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control)) return;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.N: _ = NewAsync(); break;
            case Key.O: _ = PickToOpenAsync(); break;
            case Key.V: _ = PasteAsync(); break;
            case Key.B: _nav.IsFolded = !_nav.IsFolded; break;
            case Key.D1: ShowPlace(Place.Start); break;
            case Key.D2 when _state.Pictures > 0: ShowPlace(Place.Editor); break;
            case Key.OemComma: ShowPlace(Place.Settings); break;
            default: e.Handled = false; break;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && IsVisible) Ui.Post(() => _dialogs?.Settle());
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        _nav.ApplyWindowWidth(e.NewSize.Width);
        ArrangeBrand();
        _tools.IsNarrow = e.NewSize.Width < RoomForSide;
    }

    /// <summary>Ends MatPixel, also when closing the window would only hide it.</summary>
    public void Quit()
    {
        _isQuitting = true;
        Close();
    }

    /// <summary>
    /// The computer logs off or shuts down: a window that stays open would refuse that for all of it. Avalonia 11.3 calls it "ApplicationShutdown" and never "OSShutdown". On a Mac "Quit" in the
    /// Dock has the same name, so there MatPixel closes as always.
    /// </summary>
    internal static bool IsSessionEnd(WindowCloseReason reason) => reason == WindowCloseReason.OSShutdown || (OperatingSystem.IsWindows() && reason == WindowCloseReason.ApplicationShutdown);

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _isClosed) return;
        if (IsSessionEnd(e.CloseReason))
        {
            // The system waits for nobody: a moment for the editor.
            if (_isReady.IsCompletedSuccessfully) Task.Run(() => Core.Editor.CloseAsync(TimeSpan.FromSeconds(3))).Wait(TimeSpan.FromSeconds(4));
            return;
        }
        e.Cancel = true;
        if (!_isQuitting && Core.Settings.Read().MinimizesToTray)
        {
            Hide();
            (Application.Current as App)?.OnHidden();
            return;
        }
        if (_isReady.IsCompleted) _ = CloseLaterAsync();
        else _isReady.ContinueWith(_ => Ui.Post(() => _ = CloseLaterAsync()), TaskScheduler.Default);
    }

    /// <summary>Nothing is asked: what is not saved is there again at the next start.</summary>
    private async Task CloseLaterAsync()
    {
        if (_isClosed) return;
        _isClosed = true;
        IsEnabled = false;
        if (_isReady.IsCompletedSuccessfully && !await Core.Editor.CloseAsync(CloseTime)) Core.LogFor<MainWindow>().LogWarning("The editor did not answer when MatPixel ended");
        Core.Files.RecentChanged -= RefreshSoon;
        Core.FoldersChanged -= RefreshSoon;
        Core.Connections.Changed -= RefreshSoon;
        _refresh.Stop();
        _restored.Stop();
        Close();
    }
}
