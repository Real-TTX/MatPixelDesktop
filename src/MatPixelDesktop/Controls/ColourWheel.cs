using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using MatPixelDesktop.Core.Imaging;

namespace MatPixelDesktop.Controls;

/// <summary>The hue goes around, the saturation outwards; it gets darker with the light of the colour. <see cref="RangeBase.Value"/> is the hue.</summary>
internal sealed class ColourWheel : Held
{
    private static readonly IBrush Hues = Wheel().ToImmutable(), White = Middle().ToImmutable();
    private Hsv _colour;

    static ColourWheel() => AffectsRender<ColourWheel>(ValueProperty);

    public ColourWheel()
    {
        // At the rim half of the knob lies outside.
        (Minimum, Maximum, Focusable, Width, Height, ClipToBounds, Cursor) = (0, 360, false, 112, 112, false, new Cursor(StandardCursorType.Cross));
    }

    public Hsv Colour
    {
        get => _colour;
        set
        {
            if (_colour == value) return;
            _colour = value;
            Value = value.Hue;
            InvalidateVisual();
        }
    }

    protected override bool MoveTo(Point at)
    {
        var (x, y) = (at.X / Bounds.Width * 2 - 1, at.Y / Bounds.Height * 2 - 1);
        // Black has no hue one could see: turning the wheel means a colour.
        var next = new Hsv((Math.Atan2(x, -y) * 180 / Math.PI + 360) % 360, Math.Min(1, Math.Sqrt(x * x + y * y)), _colour.Light > 0 ? _colour.Light : 1);
        if (next == _colour) return false;
        Colour = next;
        return true;
    }

    public override void Render(DrawingContext context)
    {
        var (middle, radius) = (new Point(Bounds.Width / 2, Bounds.Height / 2), Bounds.Width / 2);
        context.DrawEllipse(Hues, null, middle, radius, radius);
        context.DrawEllipse(White, null, middle, radius, radius);
        if (_colour.Light < 1) context.DrawEllipse(new SolidColorBrush(Colors.Black, 1 - _colour.Light), null, middle, radius + 0.5, radius + 0.5);
        var angle = _colour.Hue * Math.PI / 180;
        var knob = new Point(middle.X + Math.Sin(angle) * _colour.Saturation * radius, middle.Y - Math.Cos(angle) * _colour.Saturation * radius);
        context.DrawEllipse(new SolidColorBrush(Color.Parse(_colour.ToHex())), new Pen(Brushes.White, 2), knob, 7, 7);
        context.DrawEllipse(null, new Pen(new SolidColorBrush(Colors.Black, 0.45)), knob, 8.5, 8.5);
    }

    private static ConicGradientBrush Wheel()
    {
        var brush = new ConicGradientBrush { Center = RelativePoint.Center };
        for (var i = 0; i <= 6; i++) brush.GradientStops.Add(new GradientStop(Color.Parse(new Hsv(i * 60 % 360, 1, 1).ToHex()), i / 6.0));
        return brush;
    }

    private static RadialGradientBrush Middle() => new() { GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) } };
}
