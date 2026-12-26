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
    private readonly Action<string> _choose;
    private readonly StackPanel _tools = new() { Spacing = 4 };
    private readonly Swatches _colours;
    private string? _active;

    /// <param name="choose">A tool.</param>
    /// <param name="colour">One of the two colours.</param>
    public ToolColumn(Action<string> choose, Action<string> colour)
    {
        (_choose, _colours) = (choose, new Swatches(colour) { HorizontalAlignment = HorizontalAlignment.Center });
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

    public void Show(IReadOnlyList<ToolColour> colours)
    {
        ((Control)_colours.Parent!).IsVisible = colours.Count > 0;
        _colours.Show(colours);
    }
}
