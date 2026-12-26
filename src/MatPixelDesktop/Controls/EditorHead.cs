using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MatDesktop;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>The title bar while somebody edits: the menus of the editor, the open pictures, saving and export. What it shows comes from the editor (docs/HOST.md of MatPixel), what somebody chooses goes back to it.
/// On a Mac the menus are in the menu bar (<see cref="MenuBar"/>).</summary>
internal sealed class EditorHead : Grid
{
    /// <summary>Narrower than this the buttons have no words and the picture no name.</summary>
    private const double Tight = 1010;
    private readonly Action<string> _run;
    private readonly Action<string, bool> _choose;
    private readonly Menu _menu = new() { Focusable = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<(HeadItem Item, MenuItem Entry, MatIcon Icon, TextBlock Keys)> _entries = [];
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly ScrollViewer _pictures;
    private readonly Button _add, _save, _main;
    private readonly Control[] _ofEditor;
    private readonly TextBlock _status = Ui.Text("", "MatText.Muted", wraps: false);
    private readonly DispatcherTimer _busy = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Dictionary<string, HeadTile> _tiles = [];
    private readonly Dictionary<string, Bitmap> _small = [];
    private HeadState? _state;
    private bool _isTight, _isAdding, _isStarting;

    /// <param name="home">To the start page.</param>
    /// <param name="run">An entry of a menu, by its id.</param>
    /// <param name="choose">An open picture; true closes it.</param>
    public EditorHead(Action home, Action<string> run, Action<string, bool> choose)
    {
        (_run, _choose) = (run, choose);
        ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto");
        ColumnSpacing = 10;
        Height = 40;
        VerticalAlignment = VerticalAlignment.Center;
        // Between the logo's edge or the traffic lights and the buttons of the window.
        Margin = OperatingSystem.IsMacOS() ? new Thickness(MatTitleBar.MacTrafficLights - 8, 0, 12, 0) : new Thickness(8, 0, 3 * 46 + 10, 0);

        var start = new Button { Content = new Image { Source = Ui.Logo, Width = 26, Height = 26 }, Focusable = false, Width = 38, Height = 38, VerticalAlignment = VerticalAlignment.Center }.Themed("MatButton.Icon").Named(T("Startseite", "Start page"));
        ToolTip.SetTip(start, T("Startseite", "Start page"));
        start.Click += (_, _) => home();
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { start } };
        // Not only hidden: a menu that is somewhere in the window answers to the Alt key.
        if (!OperatingSystem.IsMacOS()) left.Children.Add(_menu);

        _pictures = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _strip, VerticalAlignment = VerticalAlignment.Center };
        _pictures.PointerWheelChanged += (_, e) =>
        {
            _pictures.Offset = _pictures.Offset.WithX(_pictures.Offset.X - (e.Delta.X + e.Delta.Y) * 60);
            e.Handled = true;
        };
        _add = Ui.IconButton("plus", T("Neu oder Öffnen", "New or open"));
        _add.Focusable = false;
        _add.Click += (_, _) => Add();
        // The strip gives way, the button stays.
        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4, HorizontalAlignment = HorizontalAlignment.Center, Children = { _pictures, _add } };
        SetColumn(_add, 1);
        SetColumn(middle, 1);

        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.MaxWidth = 260;
        _save = Ui.IconButton("save", "", () => _run("save"));
        _main = Ui.Button("image-down", "", () => _run(_state?.Main.Id ?? "export"), isPrimary: true);
        (_save.Focusable, _main.Focusable, _main.MinHeight, _main.Height, _main.Padding) = (false, false, 0, 32, new Thickness(12, 0));
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _status, _save, _main } };
        SetColumn(right, 2);
        Children.AddRange([left, middle, right]);
        _ofEditor = [_menu, middle, right];

        _menu.Closed += (_, _) => Done?.Invoke();
        _busy.Tick += (_, _) => { _busy.Stop(); ShowStatus(); };
        Forget();
    }

    /// <summary>Whoever was in a menu has finished: the keys belong to the page again.</summary>
    public event Action? Done;

    public HeadMenus? Menus { get; private set; }

    /// <summary>The editor listens. The way to the start page is always open.</summary>
    public bool IsReady
    {
        get => _menu.IsEnabled;
        private set { foreach (var part in _ofEditor) part.IsEnabled = value; }
    }

    /// <summary>A menu is open; the keys belong to it.</summary>
    public bool IsOpen => _menu.IsOpen || _isAdding;

    // ---------------------------------------------------------------------------------------- what the editor says

    /// <summary>A page that comes has said nothing yet.</summary>
    /// <param name="isComing">False: there is no page, and the window says why.</param>
    public void Forget(bool isComing = true)
    {
        _state = null;
        _isStarting = isComing;
        _busy.Stop();
        IsReady = false;
        ShowStatus();
        (_save.IsVisible, _main.IsVisible, _add.IsVisible) = (_strip.Children.Count > 0, _strip.Children.Count > 0, _strip.Children.Count > 0);
    }

    public void Show(HeadMenus menus)
    {
        Menus = menus;
        _entries.Clear();
        _menu.Items.Clear();
        var letters = new HashSet<char>(menus.Keys.Keys.Where(key => key.StartsWith("alt+", StringComparison.Ordinal)).Select(key => char.ToUpperInvariant(key[^1])));
        foreach (var menu in menus.Menus) _menu.Items.Add(Make(menu, letters));
        var save = Find("save");
        var words = save is null ? "" : Hint(save);
        _save.Named(words);
        ToolTip.SetTip(_save, words);
        ShowEntries();
    }

    public void Show(HeadState state)
    {
        _state = state;
        // A question of the page wants an answer first.
        IsReady = state.Typing != "dialog";
        ShowEntries();
        ShowPictures();
        var isGiving = state.Main.Id == "give";
        _main.Content = _isTight ? new MatIcon { Icon = isGiving ? "check" : "image-down", Size = 16 } : new MatIconLabel(isGiving ? "check" : "image-down", state.Main.Text);
        _main.Named(state.Main.Text);
        ToolTip.SetTip(_main, state.Main.Hint);
        (_main.IsEnabled, _save.IsEnabled) = (!state.Off.Contains(state.Main.Id), !state.Off.Contains("save"));
        _save.IsVisible = _main.IsVisible = _add.IsVisible = true;
        // What takes only a moment is not worth a word.
        if (state.Saving != "busy") _busy.Stop();
        else if (!_busy.IsEnabled && _status.Text is not { Length: > 0 }) _busy.Start();
        if (!_busy.IsEnabled) ShowStatus();
    }

    public void Show(string picture, byte[] png)
    {
        try { _small[picture] = new Bitmap(new MemoryStream(png)); }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or IOException) { return; }
        if (_tiles.TryGetValue(picture, out var tile)) tile.Small = _small[picture];
    }

    private void ShowEntries()
    {
        if (_state is not { } state) return;
        foreach (var (item, entry, icon, keys) in _entries)
        {
            entry.IsEnabled = !state.Off.Contains(item.Id);
            icon.Opacity = keys.Opacity = entry.IsEnabled ? 1 : 0.4;
            if (state.Marks.Contains(item.Id)) icon.Icon = state.On.Contains(item.Id) ? "check" : item.Icon;
        }
    }

    private void ShowPictures()
    {
        var pictures = _state?.Pictures ?? [];
        foreach (var gone in _tiles.Keys.Except(pictures.Select(picture => picture.Id)).ToList())
        {
            _strip.Children.Remove(_tiles[gone]);
            _tiles.Remove(gone);
            _small.Remove(gone);
        }
        foreach (var picture in pictures)
        {
            var id = picture.Id;
            if (!_tiles.TryGetValue(id, out var tile))
            {
                _tiles[id] = tile = new HeadTile(() => _choose(id, false), () => _run("rename"), () => _choose(id, true)) { Small = _small.GetValueOrDefault(id) };
                _strip.Children.Add(tile);
            }
            var isActive = id == _state!.Active;
            tile.Show(picture, isActive, _isTight);
            if (isActive) Dispatcher.UIThread.Post(tile.BringIntoView, DispatcherPriority.Background);
        }
    }

    private void ShowStatus()
    {
        _status.Text = _state is null ? _isStarting ? T("Editor startet …", "Editor is starting …") : "" : _state.Saving is "busy" or "failed" or "off" ? _state.Text : "";
        _status.Use(TextBlock.ForegroundProperty, _state?.Saving is "failed" or "off" ? "Mat.WarningText" : "Mat.TextMuted");
        _status.IsVisible = _status.Text.Length > 0;
        ToolTip.SetTip(_status, _status.Text);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (e.NewSize.Width < Tight == _isTight) return;
        _isTight = !_isTight;
        foreach (var top in _menu.Items.OfType<MenuItem>()) top.Padding = Room;
        if (_state is not null) Show(_state);
    }

    // ---------------------------------------------------------------------------------------- the menus

    private MenuItem Make(HeadMenu menu, HashSet<char> letters)
    {
        // The first letter nobody has yet opens it, with Alt.
        var at = Enumerable.Range(0, menu.Text.Length).FirstOrDefault(i => char.IsAsciiLetter(menu.Text[i]) && letters.Add(char.ToUpperInvariant(menu.Text[i])), -1);
        var top = new MenuItem { Header = at < 0 ? menu.Text : menu.Text.Insert(at, "_"), Tag = at < 0 ? null : char.ToUpperInvariant(menu.Text[at]), Padding = Room, CornerRadius = new CornerRadius(7), FocusAdorner = null }.Named(menu.Text);
        foreach (var item in Tidy(menu.Items))
        {
            if (item.Line) top.Items.Add(new Separator().Use(BackgroundProperty, "Mat.Border"));
            else top.Items.Add(Make(item));
        }
        return top;
    }

    /// <summary>No line at the ends and never two of them.</summary>
    internal static IEnumerable<HeadItem> Tidy(IReadOnlyList<HeadItem> items)
    {
        HeadItem? line = null;
        var hasBegun = false;
        foreach (var item in items)
        {
            if (item.Line)
            {
                line = item;
                continue;
            }
            if (line is not null && hasBegun) yield return line;
            (line, hasBegun) = (null, true);
            yield return item;
        }
    }

    private MenuItem Make(HeadItem item)
    {
        var icon = new MatIcon { Icon = item.Icon, Size = 16 };
        // Fluent leaves room for its own key text, which knows only English.
        var keys = new TextBlock { Text = item.Keys ?? "", Margin = new Thickness(32, 0, -18, 0), HorizontalAlignment = HorizontalAlignment.Right }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        SetColumn(keys, 1);
        var entry = new MenuItem { Header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { new TextBlock { Text = item.Text }, keys } }, Icon = icon, FocusAdorner = null }.Named(item.Text);
        entry.Click += (_, _) => _run(item.Id);
        _entries.Add((item, entry, icon, keys));
        return entry;
    }

    /// <summary>The page has the keys and got Alt with this letter, or F10 (null).</summary>
    public bool HasMenu(char? letter) => IsReady && !OperatingSystem.IsMacOS() && Top(letter) is not null;

    public void OpenMenu(char? letter)
    {
        if (!HasMenu(letter) || Top(letter) is not { } top) return;
        _menu.Open();
        top.Focus(NavigationMethod.Directional);
        top.Open();
        Dispatcher.UIThread.Post(() => top.Items.OfType<MenuItem>().FirstOrDefault(item => item.IsEnabled)?.Focus(NavigationMethod.Directional), DispatcherPriority.Input);
    }

    /// <summary>Around the word of a menu.</summary>
    private Thickness Room => new(_isTight ? 6 : 10, 6);

    private MenuItem? Top(char? letter) => _menu.Items.OfType<MenuItem>().FirstOrDefault(item => letter is null || item.Tag is char own && own == letter);

    private HeadItem? Find(string id) => Menus?.Menus.SelectMany(menu => menu.Items).FirstOrDefault(item => item.Id == id);

    private static string Hint(HeadItem item) => item.Keys is null ? item.Text : $"{item.Text} ({item.Keys})";

    /// <summary>A new picture or one that is there.</summary>
    private void Add()
    {
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var item in new[] { "new", "open" }.Select(Find).OfType<HeadItem>())
        {
            var entry = Ui.MenuItem(item.Icon, item.Text, () => _run(item.Id));
            flyout.Items.Add(entry);
        }
        flyout.Closed += (_, _) =>
        {
            _isAdding = false;
            Done?.Invoke();
        };
        _isAdding = true;
        flyout.ShowAt(_add);
    }
}
