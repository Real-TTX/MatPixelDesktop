using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using MatPixelDesktop.Core.Imaging;

namespace MatPixelDesktop.Controls;

/// <summary>A colour as a small field; a click opens the wheel, the light and the digits.</summary>
internal sealed class ColourButton : Button
{
    private readonly Border _fill = new() { CornerRadius = new CornerRadius(5) };
    private readonly ColourWheel _wheel = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ValueSlider _light = new() { Height = 24 };
    private readonly HexField _hex = new();
    private Hsv _colour;

    public ColourButton(string label)
    {
        (Width, Height, MinHeight, MinWidth, Padding, CornerRadius, Focusable) = (44, 26, 0, 0, new Thickness(2), new CornerRadius(8), false);
        (HorizontalContentAlignment, VerticalContentAlignment, Content) = (HorizontalAlignment.Stretch, VerticalAlignment.Stretch, _fill);
        this.Named(label).Use(BorderBrushProperty, "Mat.BorderStrong");
        ToolTip.SetTip(this, label);
        _wheel.Named(T("Farbkreis", "Colour wheel"));
        _light.Named(T("Helligkeit", "Brightness"));
        _hex.Named(T("Farbe als Zahl", "Colour as a number"));
        var body = new StackPanel { Width = 168, Spacing = 12, Margin = new Thickness(4), Children = { _wheel, _light, _hex } };
        var flyout = new Flyout { Content = body, Placement = PlacementMode.BottomEdgeAlignedRight };
        flyout.Opened += (_, _) => Watch(isOpen: true);
        flyout.Closed += (_, _) => Watch(isOpen: false);
        Flyout = flyout;
        _wheel.Moved += isMoving => Paint(_wheel.Colour, isMoving);
        _light.Moved += isMoving => Paint(_colour with { Light = _light.Value }, isMoving);
        _hex.Changed += colour => Paint(Hsv.From(colour, _colour.Hue), isMoving: false);
    }

    protected override Type StyleKeyOverride => typeof(Button);

    /// <summary>The wheel is open: the keys belong to it.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>"#e4572e", and whether it still moves.</summary>
    public event Action<string, bool>? Changed;

    public event Action? OpenChanged;

    public void Show(string? colour)
    {
        if (_wheel.IsHeld || _light.IsHeld || Hsv.Hex(colour) is not { } hex) return;
        // The hue of a grey is not in its numbers: the wheel keeps the one it had.
        Take(_colour.ToHex() == hex ? _colour : Hsv.From(hex, _colour.Hue));
        _hex.Show(hex);
    }

    private void Watch(bool isOpen)
    {
        ChoiceBox.Watch(isOpen);
        IsOpen = isOpen;
        OpenChanged?.Invoke();
    }

    private void Paint(Hsv next, bool isMoving)
    {
        Take(next);
        _hex.Show(next.ToHex());
        Changed?.Invoke(next.ToHex(), isMoving);
    }

    private void Take(Hsv next)
    {
        (_colour, _wheel.Colour) = (next, next);
        if (!_light.IsHeld) _light.Value = next.Light;
        _fill.Background = new SolidColorBrush(Color.Parse(next.ToHex()));
    }
}
