using Avalonia;
using Avalonia.Controls;
using MatDesktop;
using MatPixelDesktop.Core.Places;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Pages;

/// <summary>One page of the window: a title, a line for messages, the content.</summary>
internal abstract class Page : UserControl
{
    protected Page(MainWindow window, string title, string? subtitle = null)
    {
        (Window, Frame) = (window, new MatPage(title, subtitle));
        Content = Frame;
    }

    protected MainWindow Window { get; }
    protected MatPage Frame { get; }

    /// <summary>The page is shown, or something on it is different.</summary>
    public virtual void Refresh() { }

    /// <summary>For tests.</summary>
    public string? Message => Frame.Message.Text;

    /// <param name="message">Null takes the last one away.</param>
    public void Say(string? message, MatInfoSeverity severity = MatInfoSeverity.Success)
    {
        if (message is null) Frame.Message.Hide();
        else Frame.Message.Show(message, severity);
    }

    /// <summary>Runs what a button does; what goes wrong is said on the page.</summary>
    protected async Task TryAsync(Func<Task> work)
    {
        Say(null);
        try { await work(); }
        catch (OperationCanceledException) { }
        catch (HttpRequestException) { Say(T("Das Internet ist gerade nicht erreichbar.", "The internet cannot be reached right now."), MatInfoSeverity.Error); }
        catch (Exception exception) when (exception is HostProblem or ConnectException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Say(exception is HostProblem problem ? problem.Text : exception.Message, MatInfoSeverity.Error);
        }
    }

    /// <summary>A heading in a column whose parts are 16 apart: nearer to what it belongs to.</summary>
    protected static TextBlock Section(string text, bool isFirst = false)
    {
        var heading = MatFormFields.Section(text, isFirst);
        heading.Margin = new Thickness(0, isFirst ? 0 : 12, 0, -5);
        return heading;
    }

    /// <summary>Settings one below the other in a card; below the last one there is no line.</summary>
    protected static Border Rows(params MatSettingRow[] rows)
    {
        rows[^1].BorderThickness = new Thickness(0);
        var column = new StackPanel { Margin = new Thickness(0, -8) };
        column.Children.AddRange(rows);
        return Ui.Card(column);
    }
}
