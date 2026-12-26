using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>The tools of the editor at the left, and below them the two colours.</summary>
internal sealed class ToolColumn : Border
{
    private readonly Action<string> _choose, _colour;
    private readonly StackPanel _tools = new() { Spacing = 4 };
    private readonly Panel _colours = new() { Width = 38, Height = 38, HorizontalAlignment = HorizontalAlignment.Center };
    private IReadOnlyList<ToolColour> _shown = [];
    private string? _active;

    /// <param name="choose">A tool.</param>
    /// <param name="colour">One of the two colours.</param>
    public ToolColumn(Action<string> choose, Action<string> colour)
    {
        (_choose, _colour) = (choose, colour);
        (Width, BorderThickness, Padding) = (50, new Thickness(0, 0, 1, 0), new Thickness(0, 8));
        this.Use(BorderBrushProperty, "Mat.Border").Use(BackgroundProperty, "Mat.Surface");
        var line = new Border { Height = 1, Width = 24, Margin = new Thickness(0, 10) }.Use(BackgroundProperty, "Mat.Border");
        var below = new StackPanel { Children = { line, _colours } };
        Grid.SetRow(below, 1);
        // In a low window the tools move, the colours stay.
        Child = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), VerticalAlignment = VerticalAlignment.Top, Children = { new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = _tools }, below } };
        this.Named(T("Werkzeuge", "Tools"));
        below.IsVisible = false;
    }

    public void Show(IReadOnlyList<EditorTool> tools)
    {
        _tools.Children.Clear();
        foreach (var tool in tools)
        {
            var button = Ui.IconButton(tool.Icon, tool.Hint, () => _choose(tool.Id));
            (button.Tag, button.Focusable, button.HorizontalAlignment) = (tool.Id, false, HorizontalAlignment.Center);
            ((MatIcon)button.Content!).Size = 18;
            ToolTip.SetPlacement(button, PlacementMode.Right);
            _tools.Children.Add(button);
            Paint(button);
        }
    }

    public void ShowActive(string tool)
    {
        if (_active == tool) return;
        _active = tool;
        foreach (var button in _tools.Children.OfType<Button>())
        {
            Paint(button);
            if (button.Tag as string == tool) button.BringIntoView();
        }
    }

    private void Paint(Button button)
    {
        var isActive = button.Tag as string == _active;
        button.Themed(isActive ? "MatButton.Primary" : "MatButton.Icon");
        (button.Width, button.Height, button.MinHeight, button.Padding) = (36, 36, 0, default);
        AutomationProperties.SetItemStatus(button, isActive ? T("gewählt", "chosen") : "");
    }

    /// <summary>The one in front at the top left, the other one behind it.</summary>
    public void Show(IReadOnlyList<ToolColour> colours)
    {
        // A new button under the pointer would lose the click that has just begun.
        if (colours.SequenceEqual(_shown)) return;
        _shown = colours;
        ((Control)_colours.Parent!).IsVisible = colours.Count > 0;
        _colours.Children.Clear();
        for (var i = colours.Count - 1; i >= 0; i--)
        {
            var (colour, isFirst) = (colours[i], i == 0);
            var swatch = new Button
            {
                Width = 26, Height = 26, MinHeight = 0, Padding = new Thickness(2), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(colour.On ? 2 : 1), Focusable = false, ZIndex = colour.On ? 1 : 0, Tag = colour.Id,
                HorizontalAlignment = isFirst ? HorizontalAlignment.Left : HorizontalAlignment.Right, VerticalAlignment = isFirst ? VerticalAlignment.Top : VerticalAlignment.Bottom,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                Content = new Border { CornerRadius = new CornerRadius(5), Background = Color.TryParse(colour.Colour, out var parsed) ? new SolidColorBrush(parsed) : null }
            }.Named(colour.Text).Use(BorderBrushProperty, colour.On ? "Mat.Accent" : "Mat.BorderStrong");
            ToolTip.SetTip(swatch, colour.Text);
            swatch.Click += (_, _) => _colour(colour.Id);
            _colours.Children.Add(swatch);
        }
    }
}
