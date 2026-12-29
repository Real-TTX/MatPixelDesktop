using System.Security;
using Microsoft.Win32;

namespace MatPixelDesktop.Core.Business;

/// <summary>
/// Starts MatPixel when the person signs in. The entry of the system is the truth: the settings show what is there.
///   Windows: a value in HKCU\...\Run
///   macOS:   ~/Library/LaunchAgents/info.schmoldt.matpixel.desktop.plist
///   Linux:   ~/.config/autostart/MatPixel.desktop
/// </summary>
/// <param name="place">The registry key or the folder; tests have one of their own.</param>
public sealed class Autostart(string? place = null)
{
    /// <summary>Given to a MatPixel that starts by itself: with the tray it shows no window.</summary>
    public const string Argument = "--autostart";
    private const string Value = "MatPixel", Label = "info.schmoldt.matpixel.desktop";

    private string RunKey => place ?? @"Software\Microsoft\Windows\CurrentVersion\Run";
    private string AgentFile => Path.Combine(place ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents"), Label + ".plist");

    public bool IsOn
    {
        get
        {
            if (OperatingSystem.IsLinux() && place is null) return File.Exists(LinuxApp.AutostartFile(Value));
            if (!OperatingSystem.IsWindows()) return File.Exists(AgentFile);
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Value) is string { Length: > 0 };
        }
    }

    public void Set(bool isOn, string program)
    {
        if (OperatingSystem.IsWindows())
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (isOn) key.SetValue(Value, $"\"{program}\" {Argument}");
            else key.DeleteValue(Value, throwOnMissingValue: false);
        }
        else if (OperatingSystem.IsLinux() && place is null)
        {
            if (isOn) LinuxApp.WriteAutostart(Value, program, Argument);
            else LinuxApp.RemoveAutostart(Value);
        }
        else if (isOn)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AgentFile)!);
            File.WriteAllText(AgentFile, Agent(program));
        }
        else File.Delete(AgentFile);
    }

    /// <summary>launchd starts the program at sign-in and leaves alone what it has started itself (an update).</summary>
    private static string Agent(string program) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>Label</key><string>{Label}</string>
          <key>ProgramArguments</key><array><string>{SecurityElement.Escape(program)}</string><string>{Argument}</string></array>
          <key>RunAtLoad</key><true/>
          <key>ProcessType</key><string>Interactive</string>
          <key>AbandonProcessGroup</key><true/>
        </dict>
        </plist>

        """.ReplaceLineEndings("\n");
}
