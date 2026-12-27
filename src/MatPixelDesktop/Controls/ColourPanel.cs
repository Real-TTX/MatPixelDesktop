using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Imaging;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>The wheel, the light, the digits, the two colours and those of the picture.</summary>
internal sealed class ColourPanel : StackPanel
{
    private readonly ToolOrders _orders;
    private readonly ColourWheel _wheel = new();
    private readonly ValueSlider _light = new() { Height = 24 };
    private readonly Swatches _swatches;
    private readonly Button _swap;
    private readonly TextBlock _title = Heading(), _lightText = Words(), _lightValue = Words(isStrong: true), _foundText = Words();
    private readonly StackPanel _found = new() { Orientation = Orientation.Horizontal, Spacing = 6 }, _foundBox;
    private ToolColour? _colour;
    private Hsv _hsv;
    private bool _isLow;

    public ColourPanel(ToolOrders orders, Action<string> run)
    {
        _orders = orders;
        (Spacing, Margin) = (10, new Thickness(12));
        _swatches = new Swatches(orders.ShowColour);
        _swap = Ui.IconButton("swap", "", () => run("swap"));
        (_swap.Focusable, _swap.HorizontalAlignment) = (false, HorizontalAlignment.Right);
        var side = new StackPanel { Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), Children = { new Panel { Children = { new Panel { HorizontalAlignment = HorizontalAlignment.Left, Children = { _swatches } }, _swap } }, Hex } };
        Grid.SetColumn(side, 1);
        _lightValue.HorizontalAlignment = HorizontalAlignment.Right;
        _foundBox = new StackPanel { Spacing = 6, IsVisible = false, Children = { _foundText, _found } };
        Children.AddRange([_title, new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { _wheel, side } }, new StackPanel { Children = { new Panel { Children = { _lightText, _lightValue } }, _light } }, _foundBox]);
        _wheel.Moved += isMoving => Paint(_wheel.Colour, isMoving);
        _light.Moved += isMoving => Paint(_hsv with { Light = _light.Value }, isMoving);
        Hex.Changed += colour =>
        {
            Take(Hsv.From(colour, _hsv.Hue));
            if (_colour is { } own) _orders.Paint(own.Id, colour);
        };
    }

    public HexField Hex { get; } = new();

    /// <summary>In a low window the layers need the room.</summary>
    public bool IsLow
    {
        set
        {
            _isLow = value;
            Arrange();
        }
    }

    public void Show(SideSet side)
    {
        (_title.Text, _lightText.Text, _foundText.Text) = (side.Say("colour"), side.Say("light"), side.Say("found"));
        _wheel.Named(side.Say("wheel"));
        _light.Named(side.Say("light"));
        Hex.Named(side.Say("hex"));
        _found.Named(side.Say("found"));
        _swap.Named(side.Swap.Hint);
        ToolTip.SetTip(_swap, side.Swap.Hint);
    }

    public void Show(IReadOnlyList<ToolColour> colours)
    {
        if (_wheel.IsHeld || _light.IsHeld) return;
        _swatches.Show(colours);
        if (colours.FirstOrDefault(colour => colour.On) is not { } now || Hsv.Hex(now.Colour) is not { } hex) return;
        _colour = now;
        // The hue of a grey is not in its numbers: the wheel keeps the one it had.
        Take(_hsv.ToHex() == hex ? _hsv : Hsv.From(hex, _hsv.Hue));
        Hex.Show(hex);
    }

    public void Show(Palette palette)
    {
        _found.Children.Clear();
        foreach (var hex in palette.Colours.Take(8).Select(Hsv.Hex).OfType<string>())
        {
            var button = new Button { Width = 24, Height = 24, MinHeight = 0, MinWidth = 0, Padding = default, CornerRadius = new CornerRadius(7), Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                Content = new Border { CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.Parse(hex)) } }.Named(hex.ToUpperInvariant()).Use(Avalonia.Controls.Primitives.TemplatedControl.BorderBrushProperty, "Mat.BorderStrong");
            ToolTip.SetTip(button, hex.ToUpperInvariant());
            button.Click += (_, _) =>
            {
                if (_colour is { } own) _orders.Paint(own.Id, hex);
            };
            _found.Children.Add(button);
        }
        Arrange();
    }

    private void Arrange()
    {
        _title.IsVisible = !_isLow;
        _foundBox.IsVisible = !_isLow && _found.Children.Count > 0;
    }

    private void Paint(Hsv next, bool isMoving)
    {
        Take(next);
        var hex = next.ToHex();
        Hex.Show(hex);
        if (_colour is { } own) _orders.Paint(own.Id, hex, isMoving);
    }

    private void Take(Hsv next)
    {
        _hsv = next;
        if (!_wheel.IsHeld) _wheel.Colour = next;
        if (!_light.IsHeld) _light.Value = next.Light;
        _lightValue.Text = $"{Math.Round(next.Light * 100, MidpointRounding.AwayFromZero)} %";
    }

    private static TextBlock Heading()
    {
        var text = Words(isStrong: true);
        text.FontWeight = FontWeight.SemiBold;
        return text;
    }

    internal static TextBlock Words(string words = "", bool isStrong = false)
    {
        var text = Ui.Text(words, isStrong ? null : "MatText.Muted", wraps: false).Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm");
        if (isStrong) text.FontWeight = FontWeight.Medium;
        return text;
    }
}
