using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>The two colours: the one in front at the top left, the other one behind it.</summary>
/// <param name="choose">The one that the wheel changes.</param>
internal sealed class Swatches(Action<string> choose) : Panel
{
    private readonly List<(ToolColour Colour, Border Fill)> _shown = [];

    protected override Size MeasureOverride(Size availableSize)
    {
        base.MeasureOverride(availableSize);
        return new Size(38, 38);
    }

    public void Show(IReadOnlyList<ToolColour> colours)
    {
        // While somebody turns the wheel only the colour changes, and a new button under the pointer would lose the click that has just begun.
        if (colours.Select(colour => colour with { Colour = "" }).SequenceEqual(_shown.Select(item => item.Colour with { Colour = "" })))
        {
            for (var i = 0; i < colours.Count; i++) _shown[i].Fill.Background = Brush(colours[i].Colour);
            return;
        }
        _shown.Clear();
        Children.Clear();
        foreach (var colour in colours)
        {
            var isFirst = _shown.Count == 0;
            var fill = new Border { CornerRadius = new CornerRadius(5), Background = Brush(colour.Colour) };
            var swatch = new Button
            {
                Width = 26, Height = 26, MinHeight = 0, Padding = new Thickness(2), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(colour.On ? 2 : 1), Focusable = false, ZIndex = colour.On ? 1 : 0, Tag = colour.Id,
                HorizontalAlignment = isFirst ? HorizontalAlignment.Left : HorizontalAlignment.Right, VerticalAlignment = isFirst ? VerticalAlignment.Top : VerticalAlignment.Bottom,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, Content = fill
            }.Named(colour.Text).Use(Avalonia.Controls.Primitives.TemplatedControl.BorderBrushProperty, colour.On ? "Mat.Accent" : "Mat.BorderStrong");
            ToolTip.SetTip(swatch, colour.Text);
            swatch.Click += (_, _) => choose(colour.Id);
            _shown.Add((colour, fill));
            Children.Insert(0, swatch);
        }
    }

    private static SolidColorBrush? Brush(string colour) => Color.TryParse(colour, out var parsed) ? new SolidColorBrush(parsed) : null;
}
