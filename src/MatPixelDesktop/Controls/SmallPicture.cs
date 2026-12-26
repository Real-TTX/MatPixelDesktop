using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using MatDesktop;

namespace MatPixelDesktop.Controls;

/// <summary>What is on a layer, with little squares behind it where nothing is; the one somebody works on has a frame in the accent.</summary>
internal sealed class SmallPicture : Control
{
    private const double Square = 5;
    private static readonly IBrush[] Light = [new ImmutableSolidColorBrush(Color.Parse("#ffffff")), new ImmutableSolidColorBrush(Color.Parse("#e3e1dd"))], Dark = [new ImmutableSolidColorBrush(Color.Parse("#3a3a38")), new ImmutableSolidColorBrush(Color.Parse("#2c2c2a"))];

    public static readonly StyledProperty<IBrush?> FrameProperty = AvaloniaProperty.Register<SmallPicture, IBrush?>(nameof(Frame));
    private Bitmap? _source;
    private bool _isChosen;

    static SmallPicture() => AffectsRender<SmallPicture>(FrameProperty);

    public SmallPicture() => this.Use(FrameProperty, "Mat.Border");

    public IBrush? Frame { get => GetValue(FrameProperty); set => SetValue(FrameProperty, value); }

    /// <summary>A mask is black where there is none.</summary>
    public bool IsMask { get; init; }

    public Bitmap? Source
    {
        get => _source;
        set
        {
            if (_source == value) return;
            _source = value;
            InvalidateVisual();
        }
    }

    public bool IsChosen
    {
        get => _isChosen;
        set
        {
            if (_isChosen == value) return;
            _isChosen = value;
            this.Use(FrameProperty, value ? "Mat.Accent" : "Mat.Border");
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ThemeVariantScope.ActualThemeVariantProperty) InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var all = new Rect(Bounds.Size);
        using (context.PushClip(new RoundedRect(all, 6)))
        {
            var squares = ActualThemeVariant == ThemeVariant.Dark ? Dark : Light;
            context.FillRectangle(IsMask ? Brushes.Black : squares[0], all);
            for (var y = 0; !IsMask && y * Square < all.Height; y++)
                for (var x = y % 2; x * Square < all.Width; x += 2) context.FillRectangle(squares[1], new Rect(x * Square, y * Square, Square, Square));
            if (_source is { } picture)
            {
                var size = Stretch.Uniform.CalculateSize(all.Size, picture.Size);
                context.DrawImage(picture, all.CenterRect(new Rect(size)));
            }
        }
        var width = _isChosen ? 2 : 1;
        context.DrawRectangle(null, new Pen(Frame, width), new RoundedRect(all.Deflate(width / 2.0), 6));
    }
}
