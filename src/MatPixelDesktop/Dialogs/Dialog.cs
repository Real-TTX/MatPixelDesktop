using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;

namespace MatPixelDesktop.Dialogs;

/// <summary>A small window with one question. The editor is a view of the system: nothing of the program can lie above it, but a window can.</summary>
internal sealed class Dialog : MatWindow
{
    private Dialog(string title, Control body, string confirm, string? cancel)
    {
        (Title, Width, SizeToContent, CanResize, ShowInTaskbar) = (title, 440, SizeToContent.Height, false, false);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var yes = new Button { Content = confirm, IsCancel = cancel is null, IsDefault = true, Theme = Ui.Theme("MatButton.Primary") };
        var no = new Button { Content = cancel, IsVisible = cancel is not null, IsCancel = true };
        yes.Click += (_, _) => Close(true);
        no.Click += (_, _) => Close(false);
        var heading = Ui.Text(title, "MatText.SectionTitle");
        Content = new StackPanel
        {
            Margin = new Thickness(24, 22), Spacing = 14,
            Children = { heading, body, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0), Children = { no, yes } } }
        };
    }

    public static async Task<bool> AskAsync(Window owner, string title, string message, string confirm, string? cancel = null) =>
        await new Dialog(title, Ui.Text(message), confirm, cancel ?? T("Abbrechen", "Cancel")).ShowDialog<bool?>(owner) == true;

    public static Task TellAsync(Window owner, string title, string message) => new Dialog(title, Ui.Text(message), "OK", null).ShowDialog(owner);
}
