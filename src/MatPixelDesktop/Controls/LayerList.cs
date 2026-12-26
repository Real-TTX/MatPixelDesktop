using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MatDesktop;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>The layers, the topmost first. Every row has the same height and only those that have room exist, so hundreds of layers cost nothing; their small pictures come when one sees the row.</summary>
internal sealed class LayerList : Panel
{
    public const double RowHeight = 48, Indent = 14;
    /// <summary>So far the pointer may shake before a row moves.</summary>
    private const double Shake = 5;

    private readonly ToolOrders _orders;
    private readonly ObservableCollection<LayerItem> _items = [];
    private readonly ItemsControl _list;
    private readonly ScrollViewer _scroll;
    private readonly Border _line, _frame;
    private readonly HashSet<LayerTile> _tiles = [];
    private readonly Dictionary<string, Bitmap> _pictures = [];
    private readonly DispatcherTimer _scrolling = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private HashSet<string> _asked = [];
    private SideSet? _side;
    private string? _active;
    private bool _isAsking;
    private Hand? _hand;

    /// <summary>A row somebody holds.</summary>
    private sealed record Hand(LayerItem Item, string Act, bool IsDouble, Point From)
    {
        public bool IsMoving { get; set; }
        /// <summary>In the list, not in what one sees of it.</summary>
        public Point At { get; set; }
        public (LayerItem Item, string Where)? To { get; set; }
    }

    public LayerList(ToolOrders orders)
    {
        _orders = orders;
        _list = new ItemsControl
        {
            ItemsSource = _items, ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<LayerItem>((_, _) => Make(), supportsRecycling: true)
        };
        _scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _scroll.ScrollChanged += (_, _) => AskSoon();
        _line = new Border { Height = 2, CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Top, IsVisible = false, IsHitTestVisible = false }.Use(Border.BackgroundProperty, "Mat.Accent");
        _frame = new Border { Height = RowHeight, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2), VerticalAlignment = VerticalAlignment.Top, IsVisible = false, IsHitTestVisible = false }.Use(Border.BorderBrushProperty, "Mat.Accent");
        (Background, ClipToBounds) = (Brushes.Transparent, true);
        Children.AddRange([_scroll, _line, _frame]);
        _scrolling.Tick += (_, _) => ScrollAlong();
    }

    public IReadOnlyList<LayerItem> Items => _items;

    /// <summary>Somebody wants the menu of this layer, which is the active one or is about to be.</summary>
    public event Action<LayerItem>? MenuWanted;

    private LayerTile Make()
    {
        var tile = new LayerTile(name => _side?.Say(name) ?? "", (item, act) => _orders.Layer(item.Row.Id, act));
        tile.AttachedToVisualTree += (_, _) =>
        {
            _tiles.Add(tile);
            AskSoon();
        };
        tile.DetachedFromVisualTree += (_, _) => _tiles.Remove(tile);
        tile.DataContextChanged += (_, _) => AskSoon();
        return tile;
    }

    // ---------------------------------------------------------------------------------------- what the editor says

    public void Show(SideSet side) => _side = side;

    public void Show(LayerState? state)
    {
        var rows = state?.Rows ?? [];
        // Only what is new between the same beginning and the same end is made: the place of the list stays.
        var (start, end) = (0, 0);
        while (start < rows.Count && start < _items.Count && _items[start].Row.Id == rows[start].Id) start++;
        while (end < rows.Count - start && end < _items.Count - start && _items[^(end + 1)].Row.Id == rows[^(end + 1)].Id) end++;
        var known = new Dictionary<string, LayerItem>();
        for (var i = _items.Count - end - 1; i >= start; i--)
        {
            known[_items[i].Row.Id] = _items[i];
            _items.RemoveAt(i);
        }
        for (var i = start; i < rows.Count - end; i++) _items.Insert(i, known.GetValueOrDefault(rows[i].Id) ?? new LayerItem(rows[i]));
        var hasGroups = rows.Any(row => row.Folded is not null);
        for (var i = 0; i < rows.Count; i++)
        {
            _items[i].HasGroups = hasGroups;
            _items[i].Show(rows[i]);
        }
        // A row that is gone cannot be held any more.
        if (_hand is { } hand && !_items.Contains(hand.Item)) Drop(isDone: false);

        var names = rows.SelectMany(row => new[] { row.Picture, row.Mask?.Picture }).OfType<string>().ToHashSet();
        foreach (var old in _pictures.Keys.Where(name => !names.Contains(name)).ToList()) _pictures.Remove(old);
        ShowPictures();
        ShowActive(state?.Active, state?.OnMask == true);
        AskSoon();
    }

    private void ShowActive(string? active, bool isOnMask)
    {
        foreach (var item in _items) (item.IsActive, item.IsOnMask) = (item.Row.Id == active, item.Row.Id == active && isOnMask);
        if (_active == active) return;
        _active = active;
        Reveal();
    }

    /// <summary>Brings the active one into sight.</summary>
    private void Reveal()
    {
        var at = _items.ToList().FindIndex(item => item.IsActive);
        if (at < 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            var (top, room, offset) = (at * RowHeight, _scroll.Viewport.Height, _scroll.Offset.Y);
            if (room <= 0) return;
            var next = top < offset ? top : top + RowHeight > offset + room ? top + RowHeight - room : offset;
            if (next != offset) _scroll.Offset = new Vector(0, next);
        }, DispatcherPriority.Background);
    }

    /// <summary>A page that comes names its pictures anew.</summary>
    public void Forget()
    {
        _pictures.Clear();
        _asked = [];
        if (_hand is not null) Drop(isDone: false);
    }

    // ---------------------------------------------------------------------------------------- small pictures

    public void Show(string name, byte[] png)
    {
        try { _pictures[name] = new Bitmap(new MemoryStream(png)); }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or IOException) { return; }
        ShowPictures();
    }

    private void ShowPictures()
    {
        foreach (var item in _items)
        {
            if (item.Row.Picture is { } picture && _pictures.TryGetValue(picture, out var small)) item.Picture = small;
            if (item.Row.Mask is { } mask && _pictures.TryGetValue(mask.Picture, out small)) item.Mask = small;
        }
    }

    /// <summary>Asks for the pictures of the rows one sees; a moment later, when it is clear which ones have room.</summary>
    public void AskSoon()
    {
        if (_isAsking) return;
        _isAsking = true;
        Dispatcher.UIThread.Post(() =>
        {
            _isAsking = false;
            var missing = _tiles.Where(tile => tile.IsEffectivelyVisible).Select(tile => tile.Item?.Row).OfType<LayerRow>()
                .SelectMany(row => new[] { row.Picture, row.Mask?.Picture }).OfType<string>().Where(name => !_pictures.ContainsKey(name)).ToHashSet();
            if (missing.IsSubsetOf(_asked)) return;
            _asked = _orders.Ask(missing) ? missing : [];
        }, DispatcherPriority.Background);
    }

    // ---------------------------------------------------------------------------------------- the pointer

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        // The buttons of a row take their own clicks.
        if (e.Handled || (e.Source as Visual)?.FindAncestorOfType<LayerTile>(includeSelf: true) is not { Item: { } item } tile) return;
        if (point.Properties.IsRightButtonPressed)
        {
            e.Handled = true;
            if (!item.IsActive) Activate(item);
            MenuWanted?.Invoke(item);
            return;
        }
        if (!point.Properties.IsLeftButtonPressed) return;
        // A finger moves the list, except on the small picture.
        var onName = e.GetPosition(tile.NameText);
        if (e.Pointer.Type == PointerType.Touch && onName.X >= 0) return;
        _hand = new Hand(item, new Rect(tile.NameText.Bounds.Size).Contains(onName) ? "name" : "open", e.ClickCount == 2, e.GetPosition(this));
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_hand is not { } hand) return;
        hand.At = e.GetPosition(this);
        if (!hand.IsMoving && Math.Abs(hand.At.Y - hand.From.Y) < Shake) return;
        if (!hand.IsMoving)
        {
            hand.IsMoving = hand.Item.IsDragged = true;
            _scrolling.Start();
        }
        ShowPlace(hand);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_hand is null || e.InitialPressMouseButton != MouseButton.Left) return;
        Drop(isDone: true);
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        Drop(isDone: false);
    }

    private void Drop(bool isDone)
    {
        if (_hand is not { } hand) return;
        _hand = null;
        _scrolling.Stop();
        hand.Item.IsDragged = _line.IsVisible = _frame.IsVisible = false;
        if (!isDone) return;
        if (hand.IsMoving)
        {
            if (hand.To is { } to) _orders.Move(hand.Item.Row.Id, to.Item.Row.Id, to.Where);
        }
        else if (hand.IsDouble) _orders.Layer(hand.Item.Row.Id, hand.Act);
        else Activate(hand.Item);
    }

    /// <summary>At once, not when the page has answered. An adjustment shows its values again, so this goes out for the active one, too.</summary>
    private void Activate(LayerItem item)
    {
        ShowActive(item.Row.Id, isOnMask: false);
        _orders.Layer(item.Row.Id, "activate");
    }

    private void ScrollAlong()
    {
        if (_hand is not { IsMoving: true } hand) return;
        const double Edge = 24;
        var by = hand.At.Y < Edge ? -8 : hand.At.Y > Bounds.Height - Edge ? 8 : 0;
        if (by == 0) return;
        _scroll.Offset = new Vector(0, Math.Clamp(_scroll.Offset.Y + by, 0, Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height)));
        ShowPlace(hand);
    }

    private void ShowPlace(Hand hand)
    {
        hand.To = PlaceAt(_items, _items.IndexOf(hand.Item), (hand.At.Y + _scroll.Offset.Y) / RowHeight);
        (_line.IsVisible, _frame.IsVisible) = (hand.To is { Where: not "into" }, hand.To is { Where: "into" });
        if (hand.To is not { } to) return;
        var (at, left) = (_items.IndexOf(to.Item), 4 + to.Item.Row.Depth * Indent);
        _frame.Margin = new Thickness(0, at * RowHeight - _scroll.Offset.Y, 0, 0);
        _line.Margin = new Thickness(left, Math.Max(0, (to.Where == "above" ? at : at + 1) * RowHeight - _scroll.Offset.Y - 1), 4, 0);
    }

    /// <summary>Where a layer would come to lie.</summary>
    /// <param name="from">The one that is held; what is in it comes along.</param>
    /// <param name="y">In rows: 2.5 is the middle of the third one.</param>
    /// <returns>Null when there is no other one.</returns>
    internal static (LayerItem Item, string Where)? PlaceAt(IReadOnlyList<LayerItem> items, int from, double y)
    {
        var to = from;
        while (to + 1 < items.Count && items[to + 1].Row.Depth > items[from].Row.Depth) to++;
        var at = Math.Clamp((int)Math.Floor(y), 0, items.Count - 1);
        if (at >= from && at <= to) at = to + 1 < items.Count ? to + 1 : from - 1;
        if (at < 0) return null;
        // The middle of a group is its inside; so is the lower edge of one that is open.
        var part = y - at;
        return (items[at], items[at].Row.Folded is { } isFolded && part > 0.28 && (part < 0.72 || !isFolded) ? "into" : part < 0.5 ? "above" : "below");
    }
}
