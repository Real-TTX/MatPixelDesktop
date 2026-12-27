using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using MatDesktop;

namespace MatPixelDesktop.Controls;

/// <summary>How often every value from black to white is there in the picture, with marks at the black, the middle and the white somebody has chosen.</summary>
internal sealed class Histogram : Control
{
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<Histogram, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> MarkProperty = AvaloniaProperty.Register<Histogram, IBrush?>(nameof(Mark));
    private IReadOnlyList<double> _heights = [];
    private (double Black, double Middle, double White)? _marks;

    static Histogram() => AffectsRender<Histogram>(FillProperty, MarkProperty);

    public Histogram()
    {
        Height = 72;
        this.Use(FillProperty, "Mat.TextFaint").Use(MarkProperty, "Mat.Accent");
    }

    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? Mark { get => GetValue(MarkProperty); set => SetValue(MarkProperty, value); }

    /// <param name="heights">256 of 0 to 100.</param>
    public void Show(IReadOnlyList<double> heights)
    {
        _heights = heights;
        InvalidateVisual();
    }

    public void ShowMarks(double black, double gamma, double white)
    {
        _marks = (black, black + (white - black) * Math.Pow(0.5, gamma), white);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        Draw(context, _heights, new Rect(Bounds.Size), Fill);
        if (_marks is not { } marks) return;
        foreach (var x in new[] { marks.Black, marks.Middle, marks.White }) context.FillRectangle(Mark!, new Rect(Math.Min(Bounds.Width - 1.5, x / 256 * Bounds.Width), 0, 1.5, Bounds.Height));
    }

    /// <summary>The heights as one shape on the lower edge of a field.</summary>
    public static void Draw(DrawingContext context, IReadOnlyList<double> heights, Rect field, IBrush? fill)
    {
        if (heights.Count < 2) return;
        var shape = new StreamGeometry();
        using (var pen = shape.Open())
        {
            pen.BeginFigure(field.BottomLeft, isFilled: true);
            for (var i = 0; i < heights.Count; i++) pen.LineTo(new Point(field.X + field.Width * i / (heights.Count - 1), field.Bottom - Math.Clamp(heights[i], 0, 100) / 100 * field.Height));
            pen.LineTo(field.BottomRight);
            pen.EndFigure(isClosed: true);
        }
        context.DrawGeometry(fill, null, shape);
    }
}
