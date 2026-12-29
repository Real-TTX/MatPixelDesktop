using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;

/// <summary>Keys, mouse and pictures on Linux: those of the X server, through xdotool and imagemagick. They go to whatever is in front, so only on a screen of its own (Xvfb with a window manager).</summary>
internal static class LinuxHand
{
    public static async Task KeyAsync(string key, bool isMain, bool isShift, bool isAlt)
    {
        // F10 by its number: by its name the xdotool of Ubuntu 26.04 presses Alt with it.
        var name = key switch { "enter" => "Return", "escape" => "Escape", "f10" => "76", _ => key };
        await RunAsync("xdotool", "key", (isMain ? "ctrl+" : "") + (isShift ? "shift+" : "") + (isAlt ? "alt+" : "") + name);
    }

    public static Task TypeAsync(string text) => RunAsync("xdotool", "type", "--delay", "40", text);

    public static async Task MoveAsync(Visual target, Point at)
    {
        var point = target.PointToScreen(at);
        await RunAsync("xdotool", "mousemove", $"{point.X}", $"{point.Y}");
    }

    public static Task PressAsync(bool isDown) => RunAsync("xdotool", isDown ? "mousedown" : "mouseup", "1");

    /// <summary>The window has the keys, not the page in it: that is a window of its own to the X server (without -f xdotool names the window around it).</summary>
    public static bool HasKeys(TopLevel window) => Run("xdotool", "getwindowfocus", "-f").Trim() == $"{(long)window.TryGetPlatformHandle()!.Handle}";

    /// <summary>The place of the window on the screen, with what the browser has drawn in it and what lies above it.</summary>
    public static void Take(TopLevel window, string file)
    {
        var (at, scale) = (window.PointToScreen(default), window.RenderScaling);
        Run("import", "-silent", "-window", "root", "-crop", $"{(int)(window.ClientSize.Width * scale)}x{(int)(window.ClientSize.Height * scale)}+{at.X}+{at.Y}", "+repage", file);
    }

    /// <summary>For the log, when something is wrong: who has the keys, and the whole screen.</summary>
    public static void Tell(Window window, string file)
    {
        foreach (var one in window.OwnedWindows.Append(window)) Console.WriteLine($"  {one.GetType().Name} {(long)one.TryGetPlatformHandle()!.Handle}: active {one.IsActive}, visible {one.IsVisible}");
        Console.WriteLine("  the keys: " + Run("xdotool", "getwindowfocus", "-f").Trim());
        Run("import", "-silent", "-window", "root", file);
    }

    /// <summary>What another program finds in the clipboard.</summary>
    public static string TextOnClipboard() => Run("timeout", "3", "xclip", "-selection", "clipboard", "-o");

    /// <summary>Before the app starts: on an X server nobody has copied on yet, Avalonia finds no names for the formats and reads nothing later on. No desktop is that empty.</summary>
    public static void UseClipboard()
    {
        Copy("before the start");
        TextOnClipboard();
    }

    /// <summary>Another program copies a text.</summary>
    public static void Copy(string text) => Run("bash", "-c", "printf %s \"$0\" | xclip -selection clipboard -i > /dev/null 2>&1", text);

    private static Task<string> RunAsync(string program, params string[] arguments) => Task.Run(() => Run(program, arguments));

    private static string Run(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true })!;
        var said = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) Console.WriteLine($"{program} {string.Join(' ', arguments)} ended with {process.ExitCode}");
        return said;
    }
}
