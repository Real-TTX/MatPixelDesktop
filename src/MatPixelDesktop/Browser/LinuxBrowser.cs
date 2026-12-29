using Avalonia.Controls;

namespace MatPixelDesktop.Browser;

/// <summary>WebKitGTK (the engine of GNOME Web) for the editor.</summary>
internal sealed class LinuxBrowser(BrowserOptions options) : IBrowser
{
    private readonly LinuxWebView _view = new();
    private string? _origin;

    public LinuxWebView View => _view;

    public Control Control => _view;

    public event Action? Crashed;

    /// <summary>WebKit ends a page by itself that uses too much; it never tells of one that only takes long.</summary>
    public event Action? Stuck { add { } remove { } }

    /// <summary>GTK cannot wait for the thread of the window: the answer is the one for the menus as they are.</summary>
    public Func<char?, bool>? OpensMenu { get; set; }

    public async Task StartAsync()
    {
        if (LinuxWebView.Missing is { } missing) throw new BrowserMissingException(missing);
        _view.Crashed += () => Ui.Post(() => Crashed?.Invoke());
        _view.KeyPressed = letter => OpensMenu?.Invoke(letter) == true;
        await _view.StartAsync(new LinuxWebOptions(Path.Combine(options.DataFolder, "browser")) { IsDeveloper = options.IsDeveloper, OpensOutside = OpensOutside });
    }

    private bool OpensOutside(Uri address)
    {
        if (address.Scheme is not ("https" or "http") || address.Authority == _origin) return false;
        Ui.Post(() => Ui.OpenExternal(address.AbsoluteUri));
        return true;
    }

    public void Navigate(Uri address)
    {
        _origin = address.Authority;
        _view.Navigate(address);
    }

    public void TakeFocus() => _view.TakeFocus();

    public void GiveFocus() => _view.GiveFocus();

    public void UseTheme(string theme) => _view.UseTheme(theme);

    public Task RunAsync(string script)
    {
        _view.Run(script);
        return Task.CompletedTask;
    }
}
