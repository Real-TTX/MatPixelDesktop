using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>What somebody does in the bar with the options.</summary>
internal interface IOptionOrders
{
    void Set(string tool, string key, object value, bool isMoving = false);
    void Press(string tool, string key);
    void ShowPanel(string id);
}

/// <summary>The row below the head: the options of the tool, and at the right undo, redo and the zoom. A tool is a list of options the editor describes; every kind of them has one function here.</summary>
internal sealed class OptionBar : Border
{
    /// <summary>Narrower than this the tool has no name, and narrower than <see cref="Wide"/> the sliders are shorter.</summary>
    private const double Tight = 1010, Wide = 1500;
    private static readonly string[] Commands = ["undo", "redo", "zoomOut", "actual", "zoomIn", "fit"];

    /// <summary>An option as it stands in the bar.</summary>
    /// <param name="Show">Its value, or none for a button.</param>
    private sealed record Part(ToolOption Option, Control Node, Action<JsonElement?, bool> Show);

    private readonly IOptionOrders _orders;
    private readonly Action<string> _run;
    private readonly MatIcon _icon = new() { Size = 16 };
    private readonly TextBlock _name = Ui.Text("", wraps: false);
    private readonly StackPanel _list = new() { Orientation = Orientation.Horizontal, Spacing = 18 }, _panels = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly ScrollViewer _scroll;
    private readonly Border _tool;
    private readonly StackPanel _end;
    private readonly Dictionary<string, Button> _commands = [];
    private readonly Dictionary<string, List<Part>> _built = [];
    private IReadOnlyList<EditorTool> _tools = [];
    private IReadOnlyList<ToolPanel> _shownPanels = [];
    private ToolState? _state;
    private string? _shown;
    private bool _isShowing;
    private double _slider = 80;

    /// <param name="run">A command of the editor.</param>
    public OptionBar(IOptionOrders orders, Action<string> run)
    {
        (_orders, _run) = (orders, run);
        (Height, BorderThickness) = (48, new Thickness(0, 0, 0, 1));
        this.Use(BorderBrushProperty, "Mat.Border").Use(BackgroundProperty, "Mat.Surface").Named(T("Optionen", "Options"));
        _icon.Use(MatIcon.ForegroundProperty, "Mat.TextMuted");
        (_name.FontWeight, _name.VerticalAlignment) = (FontWeight.SemiBold, VerticalAlignment.Center);
        _tool = new Border { Padding = new Thickness(17, 0, 18, 0), MinWidth = 116, Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, Children = { _icon, _name } } };
        _list.VerticalAlignment = VerticalAlignment.Center;
        _scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _list };
        _scroll.PointerWheelChanged += (_, e) =>
        {
            _scroll.Offset = _scroll.Offset.WithX(_scroll.Offset.X - (e.Delta.X + e.Delta.Y) * 60);
            e.Handled = true;
        };
        _scroll.ScrollChanged += (_, _) => ShowMore();
        _end = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(10, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _panels } };
        foreach (var id in Commands)
        {
            if (id == "zoomOut") _end.Children.Add(Line());
            var button = Ui.IconButton("", "", () => _run(id));
            (button.Width, button.Height, button.MinHeight, button.Focusable) = (32, 32, 0, false);
            _commands[id] = button;
            _end.Children.Add(button);
        }
        // The zoom is its own button: a click shows the picture as large as it is.
        var zoom = _commands["actual"];
        (zoom.Width, zoom.MinWidth, zoom.Padding, zoom.FontWeight) = (double.NaN, 58, new Thickness(4, 0), FontWeight.Medium);
        zoom.Use(TemplatedControl.FontSizeProperty, "Mat.FontSizeSm");
        zoom.Content = "";
        Grid.SetColumn(_scroll, 1);
        Grid.SetColumn(_end, 2);
        Child = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { _tool, _scroll, _end } };
        _end.IsVisible = _tool.IsVisible = false;
    }

    /// <summary>Somebody writes in a field, or a list is open: the keys belong to it.</summary>
    public bool HasKeys => IsTyping || _built.Values.SelectMany(parts => parts).Any(part => part.Node is ComboBox { IsDropDownOpen: true });

    public bool IsTyping => _built.Values.SelectMany(parts => parts).Any(part => part.Node.IsKeyboardFocusWithin && part.Option.Kind == "number");

    /// <summary>Somebody has begun to type or is done, or a list has closed.</summary>
    public event Action? KeysChanged;

    public void Show(IReadOnlyList<EditorTool> tools)
    {
        (_tools, _shown) = (tools, null);
        _built.Clear();
        if (_state is not null) Show(_state);
    }

    /// <summary>The words of undo, redo and the zoom are those of the menus.</summary>
    public void Show(HeadMenus menus)
    {
        foreach (var (id, button) in _commands)
        {
            if (menus.Find(id) is not { } item) continue;
            button.Named(item.Hint);
            ToolTip.SetTip(button, item.Hint);
            if (button.Content is MatIcon icon) icon.Icon = item.Icon;
        }
        _end.IsVisible = true;
    }

    public void Show(HeadState state)
    {
        foreach (var (id, button) in _commands) button.IsEnabled = !state.Off.Contains(id);
    }

    public void Show(ToolState state)
    {
        _state = state;
        _commands["actual"].Content = state.Zoom;
        ShowPanels(state.Panels);
        if (_tools.FirstOrDefault(tool => tool.Id == state.Id) is not { } tool) return;
        if (!_built.TryGetValue(tool.Id, out var parts)) _built[tool.Id] = parts = [.. tool.Options.Where(option => option.IsWhole).Select(option => Make(tool.Id, option)).OfType<Part>()];
        if (_shown != tool.Id)
        {
            _shown = tool.Id;
            (_icon.Icon, _name.Text, _tool.IsVisible) = (tool.Icon, tool.Text, true);
            _list.Children.Clear();
            _list.Children.AddRange(parts.Select(part => part.Node));
            _scroll.Offset = default;
        }
        _isShowing = true;
        foreach (var part in parts)
        {
            part.Node.IsVisible = !state.Hidden.Contains(part.Option.Key);
            part.Show(state.Values.TryGetValue(part.Option.Key, out var value) ? value : null, state.On.Contains(part.Option.Key));
        }
        _isShowing = false;
    }

    private void ShowPanels(IReadOnlyList<ToolPanel> panels)
    {
        if (panels.SequenceEqual(_shownPanels)) return;
        _shownPanels = panels;
        _panels.Children.Clear();
        foreach (var panel in panels)
        {
            var button = IconToggle(panel.Icon, panel.Text, () => _orders.ShowPanel(panel.Id));
            button.IsChecked = panel.On;
            _panels.Children.Add(button);
        }
        if (panels.Count > 0) _panels.Children.Add(Line());
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var isTight = e.NewSize.Width < Tight;
        (_name.IsVisible, _tool.MinWidth, _list.Spacing) = (!isTight, isTight ? 0 : 116, isTight ? 12 : 16);
        _slider = e.NewSize.Width < Wide ? 80 : 120;
        foreach (var slider in _built.Values.SelectMany(parts => parts).SelectMany(part => (part.Node as Panel)?.Children.OfType<ValueSlider>() ?? [])) slider.Width = _slider;
    }

    /// <summary>Options that have no room fade out at the edge: the wheel brings them.</summary>
    private void ShowMore()
    {
        var (left, right) = (_scroll.Offset.X > 1, _scroll.Offset.X + _scroll.Viewport.Width < _scroll.Extent.Width - 1);
        const double Edge = 0.06;
        _scroll.OpacityMask = !left && !right ? null : new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = { new(left ? Colors.Transparent : Colors.Black, 0), new(Colors.Black, Edge), new(Colors.Black, 1 - Edge), new(right ? Colors.Transparent : Colors.Black, 1) }
        };
    }

    // ---------------------------------------------------------------------------------------- the kinds of options

    /// <returns>Null for a kind this program does not know.</returns>
    private Part? Make(string tool, ToolOption option) => option.Kind switch
    {
        "slider" => Slider(tool, option),
        "number" => Number(tool, option),
        "choice" => Choice(tool, option),
        "list" or "font" => List(tool, option),
        "toggle" => Toggle(tool, option),
        "button" => Button(tool, option),
        "hint" => new Part(option, Words(option.Label), (_, _) => { }),
        _ => null
    };

    private Part Slider(string tool, ToolOption option)
    {
        var slider = new ValueSlider { Width = _slider }.Named(option.Label);
        var value = Ui.Text("", wraps: false);
        (value.VerticalAlignment, value.MinWidth, value.FontWeight) = (VerticalAlignment.Center, option.Max * option.Times >= 1000 ? 48 : 38, FontWeight.Medium);
        value.Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm");
        slider.Moved += isMoving =>
        {
            var now = option.ValueAt(slider.Value);
            value.Text = option.Write(now);
            _orders.Set(tool, option.Key, now, isMoving);
        };
        return new Part(option, Row(8, Words(option.Label), slider, value), (now, _) =>
        {
            if (slider.IsHeld || NumberOf(now) is not { } number) return;
            slider.Value = option.PlaceOf(number);
            value.Text = option.Write(number);
        });
    }

    private Part Number(string tool, ToolOption option)
    {
        var field = new NumberField(option);
        field.Changed += (value, isMoving) => _orders.Set(tool, option.Key, value, isMoving);
        field.Typing += () => KeysChanged?.Invoke();
        var row = Row(7, Words(option.Label), field);
        if (option.Unit.Length > 0) row.Children.Add(Words(option.Unit));
        return new Part(option, row, (now, _) =>
        {
            if (NumberOf(now) is { } number) field.Show(number);
        });
    }

    private Part Choice(string tool, ToolOption option)
    {
        var buttons = option.Options!.Select(choice =>
        {
            var button = IconToggle(choice.Icon ?? "", choice.Text, () => _orders.Set(tool, option.Key, choice.Value));
            button.Tag = choice.Value;
            return button;
        }).ToArray();
        return new Part(option, Row(2, buttons).Named(option.Label), (now, _) =>
        {
            foreach (var button in buttons) button.IsChecked = button.Tag as string == TextOf(now);
        });
    }

    private Part List(string tool, ToolOption option)
    {
        var box = new ComboBox { MinWidth = option.Kind == "font" ? 170 : 124, MaxDropDownHeight = 420, Focusable = false, VerticalAlignment = VerticalAlignment.Center }.Themed("MatRibbon.ComboBox").Named(option.Label);
        (box.Height, box.IsTextSearchEnabled) = (28, true);
        ToolTip.SetTip(box, option.Label);
        string? group = null;
        foreach (var choice in option.Options!)
        {
            if (choice.Group is not null && choice.Group != group) box.Items.Add(Heading(group = choice.Group));
            box.Items.Add(new ComboBoxItem { Content = choice.Text, Tag = choice.Value, MinHeight = 30, Padding = new Thickness(11, 4) });
        }
        box.SelectionChanged += (_, _) =>
        {
            if (!_isShowing && box.SelectedItem is ComboBoxItem { Tag: string value }) _orders.Set(tool, option.Key, value);
        };
        box.DropDownClosed += (_, _) => KeysChanged?.Invoke();
        return new Part(option, box, (now, _) =>
        {
            var value = TextOf(now);
            // The font of somebody else's text is perhaps not here: then only its name.
            box.PlaceholderText = value;
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(item => item.Tag as string == value);
        });
    }

    private Part Toggle(string tool, ToolOption option)
    {
        ToggleButton button = null!;
        void Choose() => _orders.Set(tool, option.Key, button.IsChecked == true);
        if (option.Icon is { } icon) button = IconToggle(icon, option.Label, Choose);
        else
        {
            var words = Ui.Text(option.Label, wraps: false).Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm");
            button = new CheckBox { Content = words, MinHeight = 0, Focusable = false, VerticalAlignment = VerticalAlignment.Center }.Named(option.Label);
            button.Click += (_, _) => Choose();
        }
        return new Part(option, button, (now, _) => button.IsChecked = now?.ValueKind == JsonValueKind.True);
    }

    private Part Button(string tool, ToolOption option)
    {
        var button = new ToggleButton { Content = new MatIconLabel(option.Icon ?? "", option.Label), Focusable = false, Height = 28, Padding = new Thickness(10, 0), VerticalAlignment = VerticalAlignment.Center }.Themed("MatRibbon.Toggle").Named(option.Label);
        button.Use(BorderBrushProperty, "Mat.BorderStrong").Use(TemplatedControl.FontSizeProperty, "Mat.FontSizeSm");
        button.Click += (_, _) => _orders.Press(tool, option.Key);
        return new Part(option, button, (_, isPressed) => button.IsChecked = isPressed);
    }

    // ---------------------------------------------------------------------------------------- small parts

    private static ToggleButton IconToggle(string icon, string text, Action click)
    {
        var button = new ToggleButton { Content = new MatIcon { Icon = icon, Size = 17 }, Width = 32, Height = 32, MinHeight = 0, Padding = default, HorizontalContentAlignment = HorizontalAlignment.Center, Focusable = false, VerticalAlignment = VerticalAlignment.Center }.Themed("MatRibbon.Toggle").Named(text);
        ToolTip.SetTip(button, text);
        button.Click += (_, _) => click();
        return button;
    }

    private static ComboBoxItem Heading(string text) => new ComboBoxItem { Content = text, IsEnabled = false, FontWeight = FontWeight.SemiBold, MinHeight = 28, Padding = new Thickness(11, 6, 11, 2) }.Use(TemplatedControl.FontSizeProperty, "Mat.FontSizeXs");

    private static Border Line() => new Border { Width = 1, Height = 20, Margin = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center }.Use(BackgroundProperty, "Mat.Border");

    private static TextBlock Words(string text)
    {
        var words = Ui.Text(text, "MatText.Muted", wraps: false).Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm");
        words.VerticalAlignment = VerticalAlignment.Center;
        return words;
    }

    private static StackPanel Row(double spacing, params Control[] parts)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        row.Children.AddRange(parts);
        return row;
    }

    private static double? NumberOf(JsonElement? value) => value is { ValueKind: JsonValueKind.Number } number ? number.GetDouble() : null;
    private static string? TextOf(JsonElement? value) => value is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;
}
