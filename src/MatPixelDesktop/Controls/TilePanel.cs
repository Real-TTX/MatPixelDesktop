using Avalonia;
using Avalonia.Controls;

namespace MatPixelDesktop.Controls;

/// <summary>As many columns as fit, all of one width and all rows of one height.</summary>
internal sealed class TilePanel : Panel
{
    private const double Gap = 16;

    public double MinTileWidth { get; init; } = 180;

    private (int Columns, double Width) Fit(double width)
    {
        var columns = Math.Max(1, (int)((width + Gap) / (MinTileWidth + Gap)));
        return (columns, Math.Max(0, (width - Gap * (columns - 1)) / columns));
    }

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? MinTileWidth * 4 + Gap * 3 : available.Width;
        var (columns, tile) = Fit(width);
        var height = 0.0;
        foreach (var child in Children)
        {
            child.Measure(new Size(tile, double.PositiveInfinity));
            height = Math.Max(height, child.DesiredSize.Height);
        }
        var rows = (Children.Count + columns - 1) / columns;
        return new Size(width, rows == 0 ? 0 : rows * height + (rows - 1) * Gap);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (columns, tile) = Fit(final.Width);
        var height = Children.Count == 0 ? 0 : Children.Max(child => child.DesiredSize.Height);
        for (var at = 0; at < Children.Count; at++) Children[at].Arrange(new Rect(at % columns * (tile + Gap), at / columns * (height + Gap), tile, height));
        return final;
    }
}
