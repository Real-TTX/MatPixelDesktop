using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;
using MatDesktop;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Places;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Controls;

/// <summary>What lies in one place: folders one can go into, and pictures. The way stands above it, the next ones come when the end is nearly in sight.</summary>
internal sealed class Shelf : DockPanel
{
    private const int Page = 60;

    private readonly MatPixelApp _core;
    private readonly Action<PlaceItem>? _choose;
    private readonly StackPanel _way = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _search = new TextBox { Theme = Ui.Theme("MatSearchBox"), Width = 220, Watermark = T("Suchen", "Search") }.Named(T("Suchen", "Search"));
    private readonly TilePanel _tiles = new() { MinTileWidth = 150 };
    private readonly ScrollViewer _scroll;
    private readonly ContentControl _note = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly MatSpinner _spinner = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly DispatcherTimer _later = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private PlaceStatus? _place;
    private string _folder = "";
    private int _count, _total, _turn;
    private bool _isBusy, _isShowing;

    /// <param name="choose">Takes a picture; without it only the folders count, to save into one.</param>
    public Shelf(MatPixelApp core, Action<PlaceItem>? choose)
    {
        (_core, _choose) = (core, choose);
        _scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = new Border { Child = _tiles, Padding = new Thickness(2, 2, 14, 14) } };
        _scroll.ScrollChanged += (_, _) => LoadMore();
        _later.Tick += (_, _) => _ = LoadAsync();
        _search.TextChanged += (_, _) =>
        {
            _later.Stop();
            if (!_isShowing) _later.Start();
        };
        SetDock(_search, Dock.Right);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12), MinHeight = 34, Children = { _search, _way } };
        SetDock(head, Dock.Top);
        Children.AddRange([head, new Panel { Children = { _scroll, _note, _spinner } }]);
        DetachedFromVisualTree += (_, _) =>
        {
            _later.Stop();
            _turn++;
        };
    }

    /// <summary>The connection has to be made again: leads there.</summary>
    public Action<string>? ShowConnect { get; init; }

    /// <summary>The folder that is open; null for the top.</summary>
    public string? Folder => _folder.Length > 0 ? _folder : null;

    public void Show(PlaceStatus place)
    {
        _place = place;
        _search.IsVisible = _choose is not null && place.Ability.Search;
        Go("");
    }

    private void Go(string folder)
    {
        _folder = folder;
        _isShowing = true;
        _search.Text = "";
        _isShowing = false;
        _ = LoadAsync();
    }

    private void LoadMore()
    {
        if (!_isBusy && _count < _total && _scroll.Offset.Y + _scroll.Viewport.Height > _scroll.Extent.Height - 300) _ = LoadAsync(isMore: true);
    }

    private async Task LoadAsync(bool isMore = false)
    {
        _later.Stop();
        if (_place is not { } place) return;
        var turn = isMore ? _turn : ++_turn;
        _isBusy = true;
        var search = (_search.Text ?? "").Trim();
        if (!isMore)
        {
            (_count, _total, _note.Content) = (0, 0, null);
            // Only when it takes a moment.
            DispatcherTimer.RunOnce(() => _spinner.IsVisible = _isBusy && turn == _turn && _count == 0, TimeSpan.FromMilliseconds(250));
        }
        try
        {
            var query = new PlaceQuery(_folder, search, _count, Page);
            var list = await Task.Run(() => _core.Files.ListAsync(place.Connection.Id, query, CancellationToken.None));
            if (turn != _turn) return;
            if (!isMore)
            {
                _tiles.Children.Clear();
                _scroll.Offset = default;
                ShowWay(list.Way);
            }
            _tiles.Children.AddRange(list.Items.Where(item => _choose is not null || item.IsFolder).Select(item => TileOf(place, item)));
            _count += list.Items.Count;
            _total = list.Items.Count > 0 ? list.Total : _count;
            if (_tiles.Children.Count == 0 && _count >= _total)
                _note.Content = Ui.Text(search.Length > 0 ? T("Nichts gefunden.", "Nothing found.") : _choose is not null ? T("Hier liegt noch kein Bild.", "There is no picture here yet.") : T("Hier sind keine Ordner.", "There are no folders here."), "MatText.Muted");
        }
        catch (HostProblem problem)
        {
            if (turn != _turn) return;
            if (!isMore) _tiles.Children.Clear();
            _total = _count;
            if (_count == 0) ShowProblem(place, problem);
        }
        finally
        {
            if (turn == _turn)
            {
                (_isBusy, _spinner.IsVisible) = (false, false);
                // Perhaps there is still room below.
                Dispatcher.UIThread.Post(LoadMore, DispatcherPriority.Background);
            }
        }
    }

    private void ShowProblem(PlaceStatus place, HostProblem problem)
    {
        var button = problem.Code == HostProblem.SignIn && ShowConnect is { } connect
            ? Ui.Button("key", T("Neu verbinden", "Connect again"), () => connect(place.Connection.Id))
            : Ui.Button("refresh", T("Noch einmal", "Try again"), () => _ = LoadAsync());
        button.HorizontalAlignment = HorizontalAlignment.Center;
        _note.Content = new StackPanel { Spacing = 12, MaxWidth = 360, Children = { Ui.Text(problem.Text, "MatText.Muted"), button } };
    }

    private void ShowWay(IReadOnlyList<PlaceStep> way)
    {
        _way.Children.Clear();
        PlaceStep[] steps = [new("", _place!.Name), .. way];
        foreach (var step in steps)
        {
            if (step != steps[0]) _way.Children.Add(new MatIcon { Icon = "chevron-right", Size = 14, VerticalAlignment = VerticalAlignment.Center }.Use(MatIcon.ForegroundProperty, "Mat.TextFaint"));
            if (step == steps[^1])
            {
                var name = Ui.Text(step.Name, wraps: false);
                (name.VerticalAlignment, name.FontWeight) = (VerticalAlignment.Center, Avalonia.Media.FontWeight.Medium);
                _way.Children.Add(name);
            }
            else _way.Children.Add(Ui.Link(step.Name, () => Go(step.Key)));
        }
    }

    private Tile TileOf(PlaceStatus place, PlaceItem item)
    {
        var empty = new MatIcon { Icon = item.IsFolder ? "folder" : "image", Size = 30, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Use(MatIcon.ForegroundProperty, item.IsFolder ? "Mat.AccentText" : "Mat.TextFaint");
        Control face = item.Picture is { } version ? new Picture(async () => (await _core.Files.PictureAsync(place.Connection.Id, item.Key, version, CancellationToken.None))?.Content, empty) : empty;
        var name = item.Name.EndsWith(".matpixel", StringComparison.OrdinalIgnoreCase) ? item.Name[..^9] : item.Name;
        var detail = item.IsFolder ? item.Count?.ToString("N0", Ui.Formats) ?? "" : item.Changed is { } changed ? Ui.When(changed) : "";
        var tile = new Tile(name, detail, face, () =>
        {
            if (item.IsFolder) Go(item.Key);
            else _choose!(item);
        }) { PictureHeight = _choose is null ? 64 : 104 };
        ToolTip.SetTip(tile, item.Name);
        return tile;
    }
}
