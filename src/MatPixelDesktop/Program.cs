using Avalonia;
using Avalonia.Controls;
using MatDesktop;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // A Mac and Linux have no setup of their own: MatLauncher installs MatPixel, passes the choices of the person on and waits for the end.
        if (!OperatingSystem.IsWindows() && args.Contains(Installation.Configure)) return Configure(args);
        // "Restart now" of the setting Language: the new process waits until the old one has ended.
        args = MatRestart.WaitForPrevious(args);
        // A Mac opens no window while its display sleeps (Avalonia cannot start): the start waits until somebody wakes it.
        MatDisplay.WaitUntilOn(args);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    /// <summary>Makes the choices so, without a window. 2 is a word it does not know, 1 that they could not be written.</summary>
    private static int Configure(string[] args)
    {
        try
        {
            InstallChoices.Parse(args).Apply(new Autostart(), Environment.ProcessPath!, new JsonFile<AppSettings>(AppPaths.Find().SettingsFile));
            return 0;
        }
        catch (Exception exception) when (exception is FormatException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return exception is FormatException ? 2 : 1;
        }
    }

    /// <summary>Also used by the previewer.</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .UseMatFonts()
        .UseMatAppMenu()
        // A menu is a window of its own: drawn into ours it would lie behind the browser.
        .With(new Win32PlatformOptions { OverlayPopups = false })
        .LogToTrace();
}
