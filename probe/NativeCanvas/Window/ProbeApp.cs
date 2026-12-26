using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using MatDesktop;
using MatPixelDesktop;

namespace NativeCanvas.Window;

internal sealed class ProbeApp : Application
{
    /// <summary>What happens when the window is there; without it the window stays until somebody closes it.</summary>
    public static Func<ProbeWindow, Task>? Work { get; set; }

    /// <summary>The canvas in front when the window opens.</summary>
    public static Side? First { get; set; }

    public static int Code { get; set; }

    public static int Run(string[] args)
    {
        MatDisplay.WaitUntilOn(args);
        AppBuilder.Configure<ProbeApp>().UsePlatformDetect().UseMatAppMenu().LogToTrace().StartWithClassicDesktopLifetime(args);
        return Code;
    }

    public override void Initialize() => MatTheme.Install(this, new MatThemeOptions(App.Accent, App.OnAccent) { Icon = Ui.AppIcon });

    public override void OnFrameworkInitializationCompleted()
    {
        var folder = Environment.GetEnvironmentVariable("PROBE_DATA") ?? Path.Combine(Path.GetTempPath(), "matpixel-probe");
        var desktop = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        var window = new ProbeWindow(folder);
        desktop.MainWindow = window;
        if (Work is { } work)
        {
            // A page takes no click in a window that is not the active one of its program; on Windows the messages need none.
            window.ShowActivated = OperatingSystem.IsMacOS();
            window.Opened += async (_, _) =>
            {
                try { await work(window); }
                catch (Exception exception)
                {
                    Console.WriteLine("WRONG: " + exception);
                    Code = 1;
                }
                // The browser ends with its window; only then the program.
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                window.Close();
                await Task.Delay(800);
                desktop.Shutdown(Code);
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
