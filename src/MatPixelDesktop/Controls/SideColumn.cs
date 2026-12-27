using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using MatDesktop;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>The column beside the picture: the colour above, below it the layers or the history. What it shows comes from the editor (docs/HOST.md of MatPixel, part "side"); its own is only how wide it is.</summary>
internal sealed class SideColumn : Border
{
    public const double Usual = 280;
    private const double Least = 248, Most = 440;
    /// <summary>Lower than this the layers get the room of what is not needed.</summary>
    private const double Low = 520;
    /// <summary>So high there is room for the colour and the values of a layer.</summary>
    private const double High = 980;
    private static readonly ToolOption OpacityOption = new("slider", "", "opacity", 0, 1, 0.01, "%", 100);

    private readonly ToolOrders _orders;
    private readonly Action<string> _run;
    private readonly ColourPanel _colour;
    private readonly LayerList _list;
    private readonly HistoryList _steps;
    private readonly TabItem _layersTab = new() { Focusable = false }, _historyTab = new() { Focusable = false };
    private readonly ChoiceBox _blend = new("");
    private readonly ValueSlider _opacity = new() { Height = 24 };
    private readonly TextBlock _opacityText = ColourPanel.Words(), _opacityValue = ColourPanel.Words(isStrong: true);
    private readonly StackPanel _layerButtons = Buttons(), _historyButtons = Buttons();
    private readonly List<(string Id, Button Button)> _commands = [];
    private readonly Border _edge, _colourLine, _valuesLine;
    private SideSet? _side;
    private LayerState? _layers;
    private HeadState? _head;
    private bool? _isGroup;
    private string? _menuFor;
    private bool _isMenuOpen;
    private (double Width, double X)? _pulled;

    public SideColumn(ToolOrders orders, Action<string> run)
    {
        (_orders, _run) = (orders, run);
        (Width, BorderThickness) = (Usual, new Thickness(1, 0, 0, 0));
        this.Use(BorderBrushProperty, "Mat.Border").Use(BackgroundProperty, "Mat.Surface").Named(T("Farbe und Ebenen", "Colour and layers"));
        _colour = new ColourPanel(orders, run);
        _colour.Hex.Typing += () => KeysChanged?.Invoke();
        _list = new LayerList(orders);
        _list.MenuWanted += item =>
        {
            _menuFor = item.Row.Id;
            OpenMenu();
        };
        _steps = new HistoryList(orders.Step) { Margin = new Thickness(6, 0) };

        _blend.HorizontalAlignment = HorizontalAlignment.Stretch;
        (_blend.MinWidth, _blend.VerticalAlignment) = (0, VerticalAlignment.Bottom);
        _blend.Chosen += value =>
        {
            if (_layers is { } layers) _orders.Mix(layers.Active, "blend", value);
        };
        _blend.DropDownClosed += (_, _) => KeysChanged?.Invoke();
        _opacityValue.HorizontalAlignment = HorizontalAlignment.Right;
        _opacity.Moved += isMoving =>
        {
            var value = OpacityOption.ValueAt(_opacity.Value);
            _opacityValue.Text = OpacityOption.Write(value);
            if (_layers is { } layers) _orders.Mix(layers.Active, "opacity", value, isMoving);
        };
        var opacity = new StackPanel { Children = { new Panel { Children = { _opacityText, _opacityValue } }, _opacity } };
        Grid.SetColumn(opacity, 1);
        var mix = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 14, Margin = new Thickness(12, 10, 12, 8), Children = { _blend, opacity } };
        _layersTab.Content = Rows(mix, _list, _layerButtons);
        _historyTab.Content = Rows(new Border { Height = 8 }, _steps, _historyButtons);
        var tabs = new TabControl { Items = { _layersTab, _historyTab }, Focusable = false, Padding = default, ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 4, 0, 0) }) };
        tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source == tabs) KeysChanged?.Invoke();
        };

        Values = new ValuesPanel(orders);
        Values.KeysChanged += () => KeysChanged?.Invoke();
        (_colourLine, _valuesLine) = (Line(), Line());
        Grid.SetRow(_colourLine, 1);
        Grid.SetRow(Values, 2);
        Grid.SetRow(_valuesLine, 3);
        Grid.SetRow(tabs, 4);
        _edge = new Border { Width = 6, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeWestEast) };
        _edge.PointerPressed += Pull;
        _edge.PointerMoved += (_, e) =>
        {
            if (_pulled is { } pulled) Width = Fit(pulled.Width + pulled.X - e.GetPosition(TopLevel.GetTopLevel(this)).X);
        };
        _edge.PointerReleased += (_, _) => LetGo();
        _edge.PointerCaptureLost += (_, _) => LetGo();
        Child = new Panel { Children = { new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*"), Children = { _colour, _colourLine, Values, _valuesLine, tabs } }, _edge } };
        ArrangeRoom();
    }

    /// <summary>The values of what is chosen; they take the place of the colour where there is no room for both.</summary>
    public ValuesPanel Values { get; }

    /// <summary>Somebody has made it wider or narrower.</summary>
    public event Action<double>? WidthChosen;

    /// <summary>Somebody has begun to type or is done, or a list or menu has closed.</summary>
    public event Action? KeysChanged;

    public bool IsTyping => _colour.Hex.IsKeyboardFocusWithin || Values.Form?.IsTyping == true;

    /// <summary>The keys belong to a field, a list or a menu of the column.</summary>
    public bool HasKeys => IsTyping || _isMenuOpen || _blend.IsDropDownOpen || Values.Form?.HasKeys == true;

    public LayerList Layers => _list;

    public static double Fit(double width) => width > 0 ? Math.Clamp(width, Least, Most) : Usual;

    // ---------------------------------------------------------------------------------------- what the editor says

    public void Show(SideSet side)
    {
        (_side, _isGroup) = (side, null);
        _colour.Show(side);
        _list.Show(side);
        (_layersTab.Header, _historyTab.Header, _opacityText.Text) = (Small(side.Say("layers")), Small(side.Say("history")), side.Say("opacity"));
        _blend.Named(side.Say("blend"));
        ToolTip.SetTip(_blend, side.Say("blend"));
        _opacity.Named(side.Say("opacity"));
        _commands.Clear();
        Fill(_layerButtons, side.Layers);
        Fill(_historyButtons, side.History);
        if (_layers is not null) Show(_layers);
        if (_head is not null) Show(_head);
    }

    public void Show(HeadState state)
    {
        _head = state;
        foreach (var (id, button) in _commands) button.IsEnabled = !state.Off.Contains(id);
    }

    public void Show(LayerState? layers)
    {
        _layers = layers;
        _list.Show(layers);
        if (layers is null || _side is null) return;
        if (_isGroup != layers.Group)
        {
            _isGroup = layers.Group;
            _blend.Fill(layers.Group ? [_side.Through, .. _side.Blends] : _side.Blends);
        }
        _blend.Show(layers.Blend);
        if (!_opacity.IsHeld)
        {
            _opacity.Value = OpacityOption.PlaceOf(layers.Opacity);
            _opacityValue.Text = OpacityOption.Write(layers.Opacity);
        }
        OpenMenu();
    }

    public void Show(EditorForm? card)
    {
        Values.Show(card);
        ArrangeRoom();
    }

    public void Show(FormState? values) => Values.Show(values);
    public void Show(FormCounts? counts) => Values.Show(counts);
    public void Show(HistoryState history) => _steps.Show(history);
    public void Show(Palette palette) => _colour.Show(palette);
    public void Show(IReadOnlyList<ToolColour> colours) => _colour.Show(colours);
    public void Show(string name, byte[] png) => _list.Show(name, png);

    public void Forget()
    {
        _menuFor = null;
        _list.Forget();
    }

    // ---------------------------------------------------------------------------------------- buttons and menus

    private void Fill(StackPanel row, IReadOnlyList<HeadItem> items)
    {
        row.Children.Clear();
        foreach (var item in items)
        {
            var button = Ui.IconButton(item.Icon, item.Hint);
            (button.Focusable, button.Width, button.Height, button.MinHeight, button.Padding) = (false, 32, 32, 0, default);
            if (item.Items is null)
            {
                button.Click += (_, _) => _run(item.Id);
                _commands.Add((item.Id, button));
            }
            else button.Click += (_, _) => Open(button, item.Id == "more" ? _layers?.Menu ?? [] : item.Items, PlacementMode.TopEdgeAlignedRight);
            row.Children.Add(button);
        }
    }

    /// <summary>The menu is that of the active layer: for another one it waits until the editor says so.</summary>
    private void OpenMenu()
    {
        if (_menuFor is not { } id || _layers is not { } layers || layers.Active != id) return;
        _menuFor = null;
        Open(_list, layers.Menu, PlacementMode.Pointer);
    }

    private void Open(Control at, IReadOnlyList<HeadItem> items, PlacementMode placement)
    {
        var menu = new FreshMenu(() => HeadEntry.Menu(items, _head, _run)) { Placement = placement };
        menu.Closed += (_, _) =>
        {
            ChoiceBox.Watch(isOpen: false);
            _isMenuOpen = false;
            KeysChanged?.Invoke();
        };
        _isMenuOpen = true;
        ChoiceBox.Watch(isOpen: true);
        menu.ShowAt(at);
    }

    // ---------------------------------------------------------------------------------------- how wide and how high

    private void Pull(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        if (e.ClickCount == 2)
        {
            Width = Usual;
            WidthChosen?.Invoke(Width);
            return;
        }
        _pulled = (Width, e.GetPosition(TopLevel.GetTopLevel(this)).X);
        e.Pointer.Capture(_edge);
    }

    private void LetGo()
    {
        if (_pulled is not { } pulled) return;
        _pulled = null;
        if (Width != pulled.Width) WidthChosen?.Invoke(Width);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty) _list?.AskSoon();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        ArrangeRoom();
    }

    /// <summary>A list of layers one can work with stays in every case.</summary>
    private void ArrangeRoom()
    {
        var height = Bounds.Height;
        _colour.IsLow = height < Low;
        _valuesLine.IsVisible = Values.IsVisible;
        _colour.IsVisible = _colourLine.IsVisible = !Values.IsVisible || height >= High;
        Values.MaxHeight = Math.Max(200, height - (_colour.IsVisible ? 480 : 210));
    }

    private static Border Line() => new Border { Height = 1 }.Use(BackgroundProperty, "Mat.Border");

    private static Grid Rows(Control top, Control middle, StackPanel buttons)
    {
        var end = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(8, 6), Child = buttons }.Use(BorderBrushProperty, "Mat.Border");
        if (middle is LayerList) middle.Margin = new Thickness(6, 0);
        Grid.SetRow(middle, 1);
        Grid.SetRow(end, 2);
        return new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { top, middle, end } };
    }

    private static StackPanel Buttons() => new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private static TextBlock Small(string text) => Ui.Text(text, wraps: false).Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm");
}
