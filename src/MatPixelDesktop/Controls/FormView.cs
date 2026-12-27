using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>The fields of a form of the editor one below the other: the values beside the picture, or a dialog. What stands in them comes from the editor, what somebody does goes back at once. Every kind of field has one function here.</summary>
internal sealed class FormView : StackPanel
{
    /// <param name="Show">Its value; none when the editor says nothing of it.</param>
    private sealed record Part(ToolOption Field, Control Node, Action<JsonElement?> Show);

    private static readonly Dictionary<string, IBrush> Lines = new() { ["red"] = Brush.Parse("#e5484d"), ["green"] = Brush.Parse("#30a46c"), ["blue"] = Brush.Parse("#3e8bff") };

    private readonly EditorForm _form;
    private readonly ToolOrders _orders;
    private readonly bool _isDialog;
    private readonly List<Part> _parts = [];
    /// <summary>What a switch switches: hidden when nothing of it has a use.</summary>
    private readonly List<(StackPanel Inside, List<Control> Nodes)> _sections = [];
    /// <summary>Values that are only on their way as something that moves.</summary>
    private readonly Dictionary<string, object> _moving = [];
    private Histogram? _histogram;
    private CurveField? _curve;
    private Action? _showCurve;
    private FormCounts? _counts;

    public FormView(EditorForm form, ToolOrders orders, bool isDialog)
    {
        (_form, _orders, _isDialog, Spacing) = (form, orders, isDialog, isDialog ? 16 : 10);
        var fields = form.Fields.Where(field => field.IsWhole).ToList();
        Grid? pair = null;
        (StackPanel Inside, List<Control> Nodes)? section = null;
        Panel? head = null;
        foreach (var field in fields)
        {
            if (Make(field) is not { } part) continue;
            _parts.Add(part);
            if (field.Kind == "switch")
            {
                head = new Panel { Children = { part.Node } };
                section = (new StackPanel { Spacing = Spacing }, []);
                _sections.Add(section.Value);
                Children.Add(new Border { BorderThickness = new Thickness(0, _sections.Count > 1 ? 1 : 0, 0, 0), Padding = new Thickness(0, _sections.Count > 1 ? 8 : 0, 0, 0), Child = new StackPanel { Spacing = 6, Children = { head, section.Value.Inside } } }.Use(Border.BorderBrushProperty, "Mat.Border"));
            }
            else if (section is { } own)
            {
                if (field.Kind == "colour" && head!.Children.Count == 1)
                {
                    // Beside the name of what it belongs to.
                    var button = ((Panel)part.Node).Children.OfType<ColourButton>().Single();
                    ((Panel)part.Node).Children.Clear();
                    button.HorizontalAlignment = HorizontalAlignment.Right;
                    head.Children.Add(button);
                    _parts[^1] = part with { Node = button };
                }
                else
                {
                    own.Inside.Children.Add(part.Node);
                    own.Nodes.Add(part.Node);
                }
            }
            else if (field.Pair)
            {
                if (pair is null) Children.Add(pair = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 14 });
                Grid.SetColumn(part.Node, pair.Children.Count);
                pair.Children.Add(part.Node);
                if (pair.Children.Count == 2) pair = null;
            }
            else Children.Add(part.Node);
        }
    }

    /// <summary>Somebody writes in a field, or a list or the wheel is open.</summary>
    public bool HasKeys => IsTyping || IsOnCurve || _parts.Select(part => part.Node).SelectMany(node => node is Panel panel ? panel.Children : [node]).Any(node => node is ColourButton { IsOpen: true });

    public bool IsTyping => _parts.Any(part => part.Field.Kind is "number" or "text" && part.Node.IsKeyboardFocusWithin);

    /// <summary>The arrows move a point of the curve. The commands of the editor go on.</summary>
    public bool IsOnCurve => _curve?.IsFocused == true;

    /// <summary>Somebody has begun to type or is done, or the wheel has closed.</summary>
    public event Action? KeysChanged;

    /// <summary>A click elsewhere: the keys do not stay with the curve.</summary>
    public void LeaveCurve(object? clicked)
    {
        if (IsOnCurve && clicked != _curve) TopLevel.GetTopLevel(this)?.FocusManager?.ClearFocus();
    }

    /// <summary>The first field one can write in.</summary>
    public Control? First => _parts.Select(part => part.Node).SelectMany(node => new[] { node, (node as ContentControl)?.Content as Control }).OfType<TextBox>().FirstOrDefault();

    public void Show(FormState state)
    {
        foreach (var part in _parts)
        {
            part.Node.IsVisible = !state.Hidden.Contains(part.Field.Key) || part.Field.Key.Length == 0;
            part.Show(state.Values.TryGetValue(part.Field.Key, out var value) ? value : null);
        }
        foreach (var (inside, nodes) in _sections) inside.IsVisible = nodes.Any(node => node.IsVisible);
        double Of(string key, double other) => state.Values.TryGetValue(key, out var value) && NumberOf(value) is { } number ? number : other;
        _histogram?.ShowMarks(Of("black", 0), Of("gamma", 1), Of("white", 255));
    }

    public void Show(FormCounts counts)
    {
        _counts = counts;
        if (counts.Heights.TryGetValue("all", out var all)) _histogram?.Show(all);
        _showCurve?.Invoke();
    }

    /// <summary>What was only on its way arrives for good: before a button that takes all of it.</summary>
    public void Flush()
    {
        foreach (var (key, value) in _moving.ToList()) Fill(key, value);
    }

    private void Fill(string key, object value, bool isMoving = false)
    {
        if (isMoving) _moving[key] = value;
        else _moving.Remove(key);
        _orders.Fill(_form.Id, key, value, isMoving);
    }

    // ---------------------------------------------------------------------------------------- the kinds of fields

    /// <returns>Null for a kind this program does not know.</returns>
    private Part? Make(ToolOption field) => field.Kind switch
    {
        "slider" => Slider(field),
        "number" => Number(field),
        "text" => Text(field),
        "choice" => _isDialog ? Cards(field) : Tabs(field),
        "toggle" => Toggle(field),
        "switch" => Switch(field),
        "colour" => Colour(field),
        "steps" => Steps(field),
        "sizes" => Sizes(field),
        "anchor" => Anchor(field),
        "note" => Note(field),
        "hint" => new Part(field, Ui.Text(field.Label), _ => { }),
        "keys" => Keys(field),
        "histogram" => Counts(field),
        "curve" => Curve(field),
        _ => null
    };

    private Part Slider(ToolOption field)
    {
        var slider = new ValueSlider { Height = 24, Focusable = _isDialog }.Named(field.Label);
        var value = Words("", isStrong: true);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        void Send(bool isMoving)
        {
            var now = field.ValueAt(slider.Value);
            value.Text = field.Write(now);
            Fill(field.Key, now, isMoving);
        }
        slider.Moved += Send;
        slider.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
            slider.Value = field.PlaceOf(field.Fit(field.ValueAt(slider.Value) + (e.Key is Key.Right or Key.Up ? field.Step : -field.Step)));
            Send(isMoving: false);
            e.Handled = true;
        };
        return new Part(field, new StackPanel { Children = { new Panel { Children = { Words(field.Label), value } }, slider } }, now =>
        {
            if (slider.IsHeld || NumberOf(now) is not { } number) return;
            slider.Value = field.PlaceOf(number);
            value.Text = field.Write(number);
        });
    }

    private Part Number(ToolOption field)
    {
        var box = new NumberField(field, isInForm: true);
        box.Changed += (value, isMoving) =>
        {
            // A button has taken it already: leaving the field says it a second time.
            if (isMoving || _moving.ContainsKey(field.Key)) Fill(field.Key, value, isMoving);
        };
        box.Typing += () => KeysChanged?.Invoke();
        if (field.Unit.Length > 0)
        {
            var unit = Words(field.Unit);
            (unit.Margin, unit.VerticalAlignment) = (new Thickness(0, 0, 11, 0), VerticalAlignment.Center);
            box.InnerRightContent = unit;
        }
        return new Part(field, Labelled(field, box), now =>
        {
            if (NumberOf(now) is { } number) box.Show(number);
        });
    }

    private Part Text(ToolOption field)
    {
        var box = new TextField(field.Label, field.Most, field.Placeholder);
        box.Changed += text => Fill(field.Key, text, isMoving: true);
        box.LostFocus += (_, _) =>
        {
            if (_moving.TryGetValue(field.Key, out var text)) Fill(field.Key, text);
        };
        return new Part(field, Labelled(field, box), now => box.Show(TextOf(now) ?? ""));
    }

    /// <summary>The form keeps the distances, not each field.</summary>
    private static MatFormField Labelled(ToolOption field, Control content) => new() { Label = field.Label, Content = content, Margin = default };

    /// <summary>One of a few beside each other, in the narrow column.</summary>
    private Part Tabs(ToolOption field)
    {
        var (node, show) = Segments(field.Label, field.Options!, value => Fill(field.Key, value));
        return new Part(field, node, now => show(TextOf(now)));
    }

    private static (Control Node, Action<string?> Show) Segments(string label, IReadOnlyList<ToolChoice> options, Action<string> choose)
    {
        var buttons = options.Select(option =>
        {
            var words = Words(option.Text);
            words.TextTrimming = TextTrimming.CharacterEllipsis;
            var button = new ToggleButton { Content = words, Tag = option.Value, Focusable = false, Height = 26, MinHeight = 0, Padding = new Thickness(4, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center }.Themed("MatRibbon.Toggle").Named(option.Text);
            // It looks like all others, without the grey of a label.
            words.ClearValue(TextBlock.ForegroundProperty);
            button.Click += (_, _) => choose(option.Value);
            return button;
        }).ToArray();
        var row = new UniformGrid { Rows = 1 };
        row.Children.AddRange(buttons);
        var node = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(2), Child = row }.Use(Border.BackgroundProperty, "Mat.Surface2").Named(label);
        return (node, value =>
        {
            foreach (var button in buttons) button.IsChecked = button.Tag as string == value;
        });
    }

    /// <summary>The same with room for it.</summary>
    private Part Cards(ToolOption field)
    {
        var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        foreach (var option in field.Options!)
        {
            var words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (option.Swatch is { } swatch) words.Children.Add(SwatchOf(swatch));
            words.Children.Add(new TextBlock { Text = option.Text, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(Card(option, words, new Thickness(12, 0), 34, value => Fill(field.Key, value)));
        }
        return new Part(field, Labelled(field, row), now => Check(row, TextOf(now)));
    }

    private static ToggleButton Card(ToolChoice option, Control content, Thickness padding, double height, Action<string> choose)
    {
        var button = new ToggleButton { Content = content, Tag = option.Value, Height = height, MinHeight = 0, Padding = padding, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center }.Themed("MatRibbon.GalleryEntry").Named(option.Text);
        button.Click += (_, _) =>
        {
            // The editor says which one it is: until then this one.
            Check((Panel)button.Parent!, option.Value);
            choose(option.Value);
        };
        return button;
    }

    private static void Check(Panel all, string? value)
    {
        foreach (var button in all.Children.OfType<ToggleButton>()) button.IsChecked = button.Tag as string == value;
    }

    private static Border SwatchOf(string kind)
    {
        var swatch = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true }.Use(Border.BorderBrushProperty, "Mat.BorderStrong");
        switch (kind)
        {
            case "white": swatch.Background = Brushes.White; break;
            case "none":
                var squares = new UniformGrid { Columns = 2, Rows = 2 };
                for (var i = 0; i < 4; i++) squares.Children.Add(new Border { Background = i is 0 or 3 ? Brushes.White : Brush.Parse("#c9c9ce") });
                swatch.Child = squares;
                break;
            // The background colour stands beside the tools; here it is only meant.
            default: swatch.Child = new MatIcon { Icon = "droplet", Size = 11 }; break;
        }
        return swatch;
    }

    private Part Toggle(ToolOption field)
    {
        var box = new CheckBox { Content = new TextBlock { Text = field.Label, TextWrapping = TextWrapping.Wrap }, MinHeight = 0, Focusable = _isDialog }.Named(field.Label);
        box.Click += (_, _) => Fill(field.Key, box.IsChecked == true);
        return new Part(field, box, now => box.IsChecked = now?.ValueKind == JsonValueKind.True);
    }

    private Part Switch(ToolOption field)
    {
        var box = new CheckBox { Content = new TextBlock { Text = field.Label, FontWeight = FontWeight.Medium }, MinHeight = 28, Focusable = _isDialog, HorizontalAlignment = HorizontalAlignment.Left }.Named(field.Label);
        box.Click += (_, _) => Fill(field.Key, box.IsChecked == true);
        return new Part(field, box, now => box.IsChecked = now?.ValueKind == JsonValueKind.True);
    }

    private Part Colour(ToolOption field)
    {
        var button = new ColourButton(field.Label) { HorizontalAlignment = HorizontalAlignment.Right };
        button.Changed += (colour, isMoving) => Fill(field.Key, colour, isMoving);
        button.OpenChanged += () => KeysChanged?.Invoke();
        var words = Words(field.Label);
        words.VerticalAlignment = VerticalAlignment.Center;
        return new Part(field, new Panel { Children = { words, button } }, now => button.Show(TextOf(now)));
    }

    /// <summary>Buttons that set other fields.</summary>
    private Part Steps(ToolOption field)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 }.Named(field.Label);
        foreach (var option in field.Options!)
        {
            var button = new Button { Content = option.Text, Height = 28, MinHeight = 0, Padding = new Thickness(10, 0) }.Named(option.Text).Use(TemplatedControl.FontSizeProperty, "Mat.FontSizeSm");
            button.Click += (_, _) => Fill(field.Key, option.Value);
            row.Children.Add(button);
        }
        return new Part(field, row, _ => { });
    }

    private Part Sizes(ToolOption field)
    {
        var row = new UniformGrid { Rows = 1, ColumnSpacing = 8 }.Named(field.Label);
        foreach (var option in field.Options!)
        {
            var (width, height) = option.Shape switch { "wide" => (30, 20), "tall" => (18, 28), _ => (24, 24) };
            var shape = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1.5), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Use(Border.BorderBrushProperty, "Mat.TextMuted");
            var name = new TextBlock { Text = option.Text, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeight.Medium };
            var size = Ui.Text(option.Detail ?? "", "MatText.Faint", wraps: false).Use(TextBlock.FontSizeProperty, "Mat.FontSizeXs");
            size.HorizontalAlignment = HorizontalAlignment.Center;
            row.Children.Add(Card(option, new StackPanel { Spacing = 2, Children = { new Panel { Height = 36, Children = { shape } }, name, size } }, new Thickness(4, 0), 92, value => Fill(field.Key, value)));
        }
        return new Part(field, row, now => Check(row, TextOf(now)));
    }

    private Part Anchor(ToolOption field)
    {
        var places = new UniformGrid { Columns = 3, Rows = 3, Width = 112, Height = 112, ColumnSpacing = 4, RowSpacing = 4, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var option in field.Options!)
        {
            var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Center }.Use(Border.BackgroundProperty, "Mat.TextMuted");
            var button = Card(option, dot, default, 34, value => Fill(field.Key, value));
            ToolTip.SetTip(button, option.Text);
            places.Children.Add(button);
        }
        return new Part(field, Labelled(field, places), now => Check(places, TextOf(now)));
    }

    private static Part Note(ToolOption field)
    {
        var text = Ui.Text("", "MatText.Muted");
        return new Part(field, text, now => text.Text = TextOf(now) ?? "");
    }

    /// <summary>The list of shortcuts in two columns of about the same height.</summary>
    private static Part Keys(ToolOption field)
    {
        var (columns, heights) = (new[] { new StackPanel { Spacing = 18 }, new StackPanel { Spacing = 18 } }, new int[2]);
        var most = field.Groups!.Sum(group => group.Rows.Count + 2);
        foreach (var group in field.Groups!)
        {
            var to = heights[0] + (group.Rows.Count + 2) / 2 <= most / 2 ? 0 : 1;
            heights[to] += group.Rows.Count + 2;
            var part = new StackPanel { Children = { new TextBlock { Text = group.Text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) } } };
            foreach (var row in group.Rows)
            {
                var keys = Words(row.Keys);
                Grid.SetColumn(keys, 1);
                part.Children.Add(new Border
                {
                    BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 5),
                    Child = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Children = { Ui.Text(row.Text).Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm"), keys } }
                }.Use(Border.BorderBrushProperty, "Mat.Border"));
            }
            columns[to].Children.Add(part);
        }
        Grid.SetColumn(columns[1], 1);
        return new Part(field, new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 32, Margin = new Thickness(0, 0, 14, 0), Children = { columns[0], columns[1] } }, _ => { });
    }

    private Part Counts(ToolOption field)
    {
        _histogram = new Histogram().Named(field.Label);
        return new Part(field, _histogram, _ => { });
    }

    private Part Curve(ToolOption field)
    {
        var (options, curve) = (field.Options!, _curve = new CurveField().Named(field.Label));
        var (channel, value) = (options[0].Value, (JsonElement?)null);
        Action<string?> check = null!;
        void Show(bool isOther = false)
        {
            check(channel);
            if (Lines.TryGetValue(channel, out var line)) curve.Line = line;
            else curve.Use(CurveField.LineProperty, "Mat.Text");
            if (value is { } now && Curves.Read(now, channel) is { } points) curve.Show(points, isOther);
            if (_counts?.Heights.TryGetValue(channel, out var heights) == true) curve.Show(heights);
        }
        var (tabs, show) = Segments(field.Title ?? field.Label, options, chosen =>
        {
            channel = chosen;
            Show(isOther: true);
        });
        (check, _showCurve) = (show, () => Show());
        curve.Changed += (points, isMoving) => Fill(field.Key, new { channel, points = Curves.Write(points) }, isMoving);
        curve.Dropped += () =>
        {
            _moving.Remove(field.Key);
            _orders.PressIn(_form.Id, "drop");
        };
        curve.GotFocus += (_, _) => KeysChanged?.Invoke();
        curve.LostFocus += (_, _) => KeysChanged?.Invoke();
        return new Part(field, new StackPanel { Spacing = 8, Children = { tabs, curve } }, now =>
        {
            value = now;
            Show();
        });
    }

    // ---------------------------------------------------------------------------------------- small parts

    private static TextBlock Words(string text, bool isStrong = false) => ColourPanel.Words(text, isStrong);
    private static double? NumberOf(JsonElement? value) => value is { ValueKind: JsonValueKind.Number } number ? number.GetDouble() : null;
    private static string? TextOf(JsonElement? value) => value is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;
}
