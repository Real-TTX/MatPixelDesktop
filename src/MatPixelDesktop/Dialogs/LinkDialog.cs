using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using MatDesktop;
using MatPixelDesktop.Core.Places;
using MatPixelDesktop.Core.Storage;
using MatPixelDesktop.Controls;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Dialogs;

/// <summary>A link to look at a picture: whoever has it sees the picture as it was saved last.</summary>
internal sealed class LinkDialog : DialogWindow
{
    private const string Never = "", Keep = "keep";
    private readonly FileStore _files;
    private readonly string _file;
    private readonly TextBox _url = new TextBox { IsReadOnly = true }.Named(T("Link", "Link")), _to = new TextBox { Watermark = "lena@example.com" }.Named(T("An", "To"));
    private readonly CheckBox _download = new() { Content = T("Herunterladen erlauben", "Allow downloading"), IsChecked = true };
    private readonly ComboBox _days = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch }.Named(T("Gültig", "Valid"));
    private readonly StackPanel _body = new() { Spacing = 14, Margin = new Thickness(Edge, 0), IsEnabled = false };
    private readonly Control _made, _mail;
    private readonly Button _create, _end, _send;
    private readonly MatInfoBar _said = new();
    private PlaceLink? _link;
    private bool _isShowing;

    public LinkDialog(FileStore files, string file) : base(T("Link zum Ansehen", "Link to view"), 520)
    {
        (_files, _file) = (files, file);
        var copy = Ui.Button("copy", T("Kopieren", "Copy"), () => _ = CopyAsync());
        _made = Beside(_url, copy);
        _send = Ui.Button("mail", T("Senden", "Send"), () => _ = SendAsync());
        _mail = new MatFormField { Label = T("Per Mail senden an", "Send by mail to"), Content = Beside(_to, _send), Margin = default };
        _create = new Button { Content = new MatIconLabel("link", T("Link erstellen", "Create a link")), Theme = Ui.Theme("MatButton.Primary"), IsDefault = true }.Named(T("Link erstellen", "Create a link"));
        _create.Click += (_, _) => _ = ChangeAsync();
        _end = Ui.Button("x", T("Link beenden", "End the link"), () => _ = EndAsync(), isDestructive: true);
        var close = new Button { Content = T("Schließen", "Close"), IsCancel = true };
        close.Click += (_, _) => Close();
        _download.Click += (_, _) => { if (_link is not null) _ = ChangeAsync(); };
        _days.SelectionChanged += (_, _) => { if (!_isShowing && _link is not null) _ = ChangeAsync(); };
        _said.Hide();
        _body.Children.AddRange([_made, new MatFormField { Label = T("Gültig", "Valid"), Content = _days, Margin = default }, _download, _mail, _said]);
        Arrange(_body, [close, _create], _end);
        ShowLink();
        Opened += (_, _) => _ = RunAsync(async () => _link = await _files.AskAsync(_file, (place, key) => place.LinkAsync(key, CancellationToken.None)));
    }

    private static Grid Beside(Control field, Button button)
    {
        Grid.SetColumn(button, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { field, button } };
    }

    private void ShowLink()
    {
        _isShowing = true;
        (_url.Text, _made.IsVisible, _create.IsVisible, _end.IsVisible, _mail.IsVisible) = (_link?.Url ?? "", _link is not null, _link is null, _link is not null, _link?.Mail == true);
        if (_link is not null) _download.IsChecked = _link.Download;
        _days.Items.Clear();
        if (_link?.Until is { } until)
        {
            var day = until.LocalDateTime.ToString("d", Ui.Formats);
            _days.Items.Add(new ComboBoxItem { Tag = Keep, Content = until > DateTimeOffset.Now ? F("bis {0}", "until {0}", day) : F("abgelaufen am {0}", "ended on {0}", day) });
        }
        _days.Items.Add(new ComboBoxItem { Tag = Never, Content = T("ohne Ende", "without an end") });
        foreach (var days in new[] { 7, 30, 90, 365 }) _days.Items.Add(new ComboBoxItem { Tag = days.ToString(System.Globalization.CultureInfo.InvariantCulture), Content = F("{0} Tage", "{0} days", days) });
        _days.SelectedIndex = 0;
        _isShowing = false;
    }

    /// <summary>One thing after the other; what goes wrong stands below.</summary>
    private async Task<bool> RunAsync(Func<Task> work)
    {
        (_body.IsEnabled, _create.IsEnabled, _end.IsEnabled) = (false, false, false);
        _said.Hide();
        try
        {
            await work();
            ShowLink();
            return true;
        }
        catch (HostProblem problem)
        {
            _said.Show(problem.Code == HostProblem.Gone ? T("Das Bild ist dort nicht mehr. Speichere es noch einmal.", "The picture is not there any more. Save it again.") : problem.Text, MatInfoSeverity.Error);
            return false;
        }
        finally { (_body.IsEnabled, _create.IsEnabled, _end.IsEnabled) = (true, true, true); }
    }

    /// <summary>The link with what is chosen; an end that stays as it is is counted in days from today.</summary>
    private Task ChangeAsync()
    {
        var chosen = (_days.SelectedItem as ComboBoxItem)?.Tag as string ?? Never;
        int? days = chosen switch { Never => null, Keep => (int)Math.Ceiling((_link!.Until!.Value - DateTimeOffset.Now).TotalDays), _ => int.Parse(chosen, System.Globalization.CultureInfo.InvariantCulture) };
        // One that has ended begins again only when somebody chooses for how long.
        if (days < 1) return Task.CompletedTask;
        var isDownload = _download.IsChecked == true;
        return RunAsync(async () => _link = await _files.AskAsync(_file, (place, key) => place.SaveLinkAsync(key, isDownload, days, CancellationToken.None)));
    }

    private Task EndAsync() => RunAsync(async () =>
    {
        await _files.AskAsync(_file, async (place, key) =>
        {
            await place.DeleteLinkAsync(key, CancellationToken.None);
            return true;
        });
        _link = null;
    });

    private async Task SendAsync()
    {
        var to = (_to.Text ?? "").Trim();
        if (!await RunAsync(() => _files.AskAsync(_file, async (place, key) =>
        {
            await place.MailLinkAsync(key, to, "", CancellationToken.None);
            return true;
        }))) return;
        _to.Text = "";
        _said.Show(F("An {0} gesendet.", "Sent to {0}.", to), MatInfoSeverity.Success);
    }

    private async Task CopyAsync()
    {
        if (Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(_url.Text);
        _said.Show(T("Kopiert.", "Copied."), MatInfoSeverity.Success);
    }
}
