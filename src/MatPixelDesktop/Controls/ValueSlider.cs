using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using MatDesktop;

namespace MatPixelDesktop.Controls;

/// <summary>A slider in a bar, as MatUi draws it: a thin line, the way behind the knob in the accent. It only knows its place (<see cref="RangeBase.Value"/>, 0 to 1).</summary>
internal sealed class ValueSlider : Held
{
    private const double Knob = 14, Line = 4;

    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<ValueSlider, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> KnobBrushProperty = AvaloniaProperty.Register<ValueSlider, IBrush?>(nameof(KnobBrush));

    static ValueSlider() => AffectsRender<ValueSlider>(ValueProperty, FillProperty, KnobBrushProperty, BackgroundProperty, IsPointerOverProperty);

    public ValueSlider()
    {
        (Minimum, Maximum, Focusable, Height, Cursor) = (0, 1, false, 30, new Cursor(StandardCursorType.Hand));
        this.Use(BackgroundProperty, "Mat.Border").Use(FillProperty, "Mat.Accent").Use(KnobBrushProperty, "Mat.Surface");
    }

    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? KnobBrush { get => GetValue(KnobBrushProperty); set => SetValue(KnobBrushProperty, value); }

    protected override bool MoveTo(Point at)
    {
        var place = Math.Clamp((at.X - Knob / 2) / (Bounds.Width - Knob), 0, 1);
        if (place == Value) return false;
        Value = place;
        return true;
    }

    public override void Render(DrawingContext context)
    {
        var (middle, x) = (Bounds.Height / 2, Knob / 2 + Value * (Bounds.Width - Knob));
        // The whole height can be taken.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        context.DrawRectangle(Background, null, new RoundedRect(new Rect(0, middle - Line / 2, Bounds.Width, Line), Line / 2));
        context.DrawRectangle(Fill, null, new RoundedRect(new Rect(0, middle - Line / 2, x, Line), Line / 2));
        var radius = (IsPointerOver || IsHeld ? Knob + 2 : Knob) / 2 - 1;
        context.DrawEllipse(KnobBrush, new Pen(Fill, 2), new Point(x, middle), radius, radius);
    }
}
