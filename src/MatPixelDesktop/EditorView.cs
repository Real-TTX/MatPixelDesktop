using Avalonia.Controls;
using MatDesktop;
using MatPixelDesktop.Browser;

namespace MatPixelDesktop;

/// <summary>The editor of MatPixel in the browser of the system. It is made when somebody needs it first and stays, also while the start page is shown.</summary>
internal sealed class EditorView(BrowserOptions options, Func<Uri> address) : Panel
{
    /// <summary>A page that crashes again and again is not brought back for ever.</summary>
    private const int Attempts = 3;
    private readonly List<DateTime> _crashes = [];
    private IBrowser? _browser;
    private Task? _starting;
    private string _theme = "system";

    /// <summary>The page begins anew: what it said last is no longer so.</summary>
    public event Action? Reloading;

    /// <summary>There is no page and none is coming: a sentence stands in its place.</summary>
    public event Action? GivenUp;

    public event Action? Stuck;

    /// <summary><see cref="IBrowser.OpensMenu"/></summary>
    public Func<char?, bool>? OpensMenu { get; init; }

    /// <summary>False when the system has no browser: then a sentence says what to do.</summary>
    public bool HasPage => _browser is not null;

    public string PageTheme { set { _theme = value; _browser?.UseTheme(value); } }

    /// <summary>Makes the browser and loads the page, unless both are there.</summary>
    public Task StartAsync() => _browser is not null ? Task.CompletedTask : _starting is { IsCompleted: false } ? _starting : _starting = MakeAsync();

    private async Task MakeAsync()
    {
        Children.Clear();
        IBrowser? browser = null;
        try
        {
            browser = Browsers.Make(options);
            Children.Add(browser.Control);
            await browser.StartAsync();
        }
        catch (BrowserMissingException)
        {
            if (browser is not null) Children.Remove(browser.Control);
            if (OperatingSystem.IsLinux())
                Children.Add(new MatEmptyState("globe", T("Ein Baustein von Linux fehlt", "A part of Linux is missing"), T("Installiere WebKitGTK 4.1 (Debian und Ubuntu: libwebkit2gtk-4.1-0) und öffne das Bild noch einmal.", "Install WebKitGTK 4.1 (Debian and Ubuntu: libwebkit2gtk-4.1-0) and open the picture again."), null));
            else
                Children.Add(new MatEmptyState("globe", T("Ein Baustein von Windows fehlt", "A part of Windows is missing"), T("Installiere „Microsoft Edge WebView2“ und öffne das Bild noch einmal.", "Install “Microsoft Edge WebView2” and open the picture again."),
                Ui.Button("download", T("WebView2 holen", "Get WebView2"), () => Ui.OpenExternal("https://go.microsoft.com/fwlink/p/?LinkId=2124703"), isPrimary: true)));
            GivenUp?.Invoke();
            return;
        }
        _browser = browser;
        browser.UseTheme(_theme);
        browser.Crashed += OnCrashed;
        browser.Stuck += () => Stuck?.Invoke();
        browser.OpensMenu = OpensMenu;
        browser.Navigate(address());
    }

    /// <summary>The editor finds its pictures again by itself.</summary>
    private void OnCrashed()
    {
        _crashes.RemoveAll(time => time < DateTime.UtcNow.AddMinutes(-2));
        _crashes.Add(DateTime.UtcNow);
        if (_crashes.Count <= Attempts)
        {
            Reload();
            return;
        }
        _crashes.Clear();
        _browser!.Control.IsVisible = false;
        MatEmptyState? sentence = null;
        sentence = new MatEmptyState("alert", T("Der Editor stürzt immer wieder ab", "The editor keeps crashing"), T("Deine offenen Bilder sind gesichert.", "Your open pictures are safe."), Ui.Button("refresh", T("Noch einmal versuchen", "Try again"), () =>
        {
            Children.Remove(sentence!);
            _browser.Control.IsVisible = true;
            Reload();
        }, isPrimary: true));
        Children.Add(sentence);
        GivenUp?.Invoke();
    }

    public void Reload()
    {
        Reloading?.Invoke();
        _browser?.Navigate(address());
    }

    public void TakeFocus() => _browser?.TakeFocus();

    public void GiveFocus() => _browser?.GiveFocus();
}
