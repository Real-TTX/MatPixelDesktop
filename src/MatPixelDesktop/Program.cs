using Avalonia;
using Avalonia.Controls;
using MatDesktop;

namespace MatPixelDesktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // "Restart now" of the setting Language: the new process waits until the old one has ended.
        args = MatRestart.WaitForPrevious(args);
        // A Mac opens no window while its display sleeps (Avalonia cannot start): the start waits until somebody wakes it.
        MatDisplay.WaitUntilOn(args);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    /// <summary>Also used by the previewer.</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .UseMatAppMenu()
        // A menu is a window of its own: drawn into ours it would lie behind the browser.
        .With(new Win32PlatformOptions { OverlayPopups = false })
        .LogToTrace();
}
