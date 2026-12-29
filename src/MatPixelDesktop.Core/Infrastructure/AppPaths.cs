using System.Security.Cryptography;
using System.Text;

namespace MatPixelDesktop.Core.Infrastructure;

/// <summary>
/// Where MatPixel keeps its own files: settings, the names of the files it has worked with, small pictures of them, the browser of the editor with the open pictures, and the logs.
///   Windows: %LocalAppData%\MatPixel
///   macOS:   ~/Library/Application Support/MatPixel
/// </summary>
public sealed class AppPaths(string dataFolder)
{
    /// <summary>Points MatPixel to a folder of its own (tests, trying it out).</summary>
    public const string DataVariable = "MATPIXEL_DATA_DIR";

    public string DataFolder { get; } = Path.GetFullPath(dataFolder);
    public string SettingsFile => Path.Combine(DataFolder, "settings.json");
    public string LogFolder => Path.Combine(DataFolder, "logs");

    /// <summary>True when somebody pointed MatPixel to a folder of its own: it runs beside the installed one.</summary>
    public bool IsSeparate { get; init; }

    /// <summary>The name of the keys of the connections at the system; a folder of its own has keys of its own.</summary>
    public string KeyName => "info.schmoldt.matpixel.desktop.connections" + (IsSeparate ? "." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(DataFolder)))[..12].ToLowerInvariant() : "");

    public static AppPaths Find()
    {
        if (Environment.GetEnvironmentVariable(DataVariable) is { Length: > 0 } folder) return new AppPaths(folder) { IsSeparate = true };
        if (OperatingSystem.IsLinux())
        {
            // Only the person may look into it: what others make under Linux is open to everybody.
            var own = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "MatPixel");
            Directory.CreateDirectory(own, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return new AppPaths(own);
        }
        return new AppPaths(OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "MatPixel")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MatPixel"));
    }
}
