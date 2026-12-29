using Avalonia.Controls;

namespace MatPixelDesktop.Browser;

/// <param name="IsSeparate">For a MatPixel that runs beside the installed one: a Mac keeps the data of a browser by the program, not by a folder.</param>
/// <param name="IsDeveloper">Shows the tools for developers.</param>
internal sealed record BrowserOptions(string DataFolder, bool IsSeparate, bool IsDeveloper);

/// <summary>The browser of the system in a control: WebView2 (Windows), WKWebView (macOS), WebKitGTK (Linux). It shows the editor.</summary>
internal interface IBrowser
{
    Control Control { get; }

    /// <summary>Its page has crashed; the browser itself is ready for a new one.</summary>
    event Action? Crashed;

    /// <summary>The page has not answered for a while. It may only be working hard.</summary>
    event Action? Stuck;

    /// <summary>The page has the keys and got Alt with a letter, or F10 (null): true when a menu of the window opens for it. A Mac has no such keys.</summary>
    Func<char?, bool>? OpensMenu { get; set; }

    /// <summary>Throws a <see cref="BrowserMissingException"/> when the system has none.</summary>
    Task StartAsync();

    /// <summary>From here on only pages of this address open in here; every other one goes to the browser of the system.</summary>
    void Navigate(Uri address);

    /// <summary>The keys go to the page.</summary>
    void TakeFocus();

    /// <summary>The keys go to the window, for a menu.</summary>
    void GiveFocus();

    /// <summary>"light", "dark" or "system", for everything the page leaves to the browser.</summary>
    void UseTheme(string theme);

    /// <summary>A script in the page, for tests/RealWindow: it works in the editor like a person.</summary>
    Task RunAsync(string script);
}

internal sealed class BrowserMissingException(string message, Exception? inner = null) : Exception(message, inner);

internal static class Browsers
{
    /// <summary>Tests give their own: without a screen there is no native view.</summary>
    public static Func<BrowserOptions, IBrowser> Make { get; set; } = options =>
#if WINDOWS
        new WebView2Browser(options);
#else
        OperatingSystem.IsMacOS() ? new WebKitBrowser(options) : OperatingSystem.IsLinux() ? new LinuxBrowser(options) : throw new BrowserMissingException("MatPixel runs on Windows, macOS and Linux.");
#endif
}
