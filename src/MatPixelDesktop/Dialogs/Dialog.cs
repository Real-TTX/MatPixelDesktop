using Avalonia;
using Avalonia.Controls;

namespace MatPixelDesktop.Dialogs;

/// <summary>A small window with one question.</summary>
internal sealed class Dialog : DialogWindow
{
    private Dialog(string title, Control body, string confirm, string? cancel) : base(title, 440)
    {
        var yes = new Button { Content = confirm, IsCancel = cancel is null, IsDefault = true, Theme = Ui.Theme("MatButton.Primary") };
        var no = new Button { Content = cancel, IsVisible = cancel is not null, IsCancel = true };
        yes.Click += (_, _) => Close(true);
        no.Click += (_, _) => Close(false);
        body.Margin = new Thickness(Edge, 0);
        Arrange(body, [no, yes]);
    }

    public static async Task<bool> AskAsync(Window owner, string title, string message, string confirm, string? cancel = null) =>
        await new Dialog(title, Ui.Text(message), confirm, cancel ?? T("Abbrechen", "Cancel")).ShowDialog<bool?>(owner) == true;

    public static Task TellAsync(Window owner, string title, string message) => new Dialog(title, Ui.Text(message), "OK", null).ShowDialog(owner);
}
