using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MatDesktop;

namespace MatPixelDesktop.Dialogs;

/// <summary>A window that asks for something. The editor is a view of the system: nothing of the program can lie above it, but a window can.</summary>
internal abstract class DialogWindow : MatWindow
{
    protected const double Edge = 24;

    protected DialogWindow(string title, double width)
    {
        (Title, Width, SizeToContent, CanResize, ShowInTaskbar) = (title, width, SizeToContent.Height, false, false);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
    }

    /// <param name="left">What stands apart from the other buttons.</param>
    protected void Arrange(Control body, IReadOnlyList<Button> buttons, Button? left = null)
    {
        var heading = Ui.Text(Title ?? "", "MatText.SectionTitle");
        heading.Margin = new Thickness(Edge, 22, Edge, 14);
        var foot = new Panel { Margin = new Thickness(Edge, 16, Edge, 22) };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.AddRange(buttons);
        foot.Children.Add(row);
        if (left is not null)
        {
            left.HorizontalAlignment = HorizontalAlignment.Left;
            foot.Children.Add(left);
        }
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        Content = new DockPanel { Children = { heading, foot, body } };
    }
}
