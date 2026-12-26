using System.Security;

namespace MatPixelDesktop.Core.Storage;

/// <summary>Something the page has a sentence for: the codes of docs/HOST.md of MatPixel.</summary>
public sealed class HostProblem : Exception
{
    public const string Gone = "gone", Away = "away", Denied = "denied", Changed = "changed", Unreadable = "unreadable", Failed = "failed";
    /// <summary>Of the places: connect again, no space left, and what can be wrong with a mail.</summary>
    public const string SignIn = "signin", Full = "full", Address = "address", Mail = "mail";

    /// <param name="place">The name of the connection it is about; null for the files of this computer.</param>
    public HostProblem(string code, Exception? inner = null, Models.PictureFile? file = null, string? place = null) : base(code, inner) => (Code, File, Place) = (code, file, place);

    public string Code { get; }

    /// <summary>With <see cref="Changed"/>: the file as it is on the disk now.</summary>
    public Models.PictureFile? File { get; }

    public string? Place { get; }

    /// <summary>The same for a person, on the start page.</summary>
    public string Text => Code switch
    {
        Gone => T("Die Datei gibt es nicht mehr.", "The file is no longer there."),
        Away when Place is not null => T($"{Place} ist gerade nicht erreichbar.", $"{Place} cannot be reached right now."),
        Away => T("Das Laufwerk oder NAS ist gerade nicht erreichbar.", "The drive or NAS cannot be reached right now."),
        Denied => T("MatPixel darf hier nicht lesen oder schreiben.", "MatPixel may not read or write here."),
        Changed => T("Die Datei wurde inzwischen geändert.", "The file has been changed in the meantime."),
        SignIn => T($"Verbinde {Place} neu.", $"Connect {Place} again."),
        Full => Place is null ? T("Auf dem Laufwerk ist kein Platz mehr.", "The drive is full.") : T($"Bei {Place} ist kein Platz mehr.", $"{Place} has no space left."),
        Address => T("Das ist keine E-Mail-Adresse.", "That is not an e-mail address."),
        Mail => T("Die Mail ging nicht hinaus.", "The mail could not be sent."),
        Unreadable => T("MatPixel kann diese Datei nicht lesen.", "MatPixel cannot read this file."),
        _ => T("Das hat nicht geklappt.", "That did not work.")
    };

    // The numbers of Windows for "nobody there": a drive that is not ready, a server, a share, a line that is gone.
    private static readonly HashSet<int> AwayOnWindows = [21, 51, 53, 54, 55, 59, 64, 67, 121, 1222, 1231, 1232, 1236, 1256, 2250];
    // ERROR_NETWORK_ACCESS_DENIED, ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION, ERROR_LOGON_FAILURE and its relatives.
    private static readonly HashSet<int> DeniedOnWindows = [5, 19, 32, 33, 65, 86, 1326, 1327, 1330, 1331, 1909];
    // ENXIO, ENETDOWN, ENETUNREACH, ECONNRESET, ENOTCONN, ETIMEDOUT, EHOSTDOWN, EHOSTUNREACH, ESTALE.
    private static readonly HashSet<int> AwayOnMac = [6, 50, 51, 54, 57, 60, 64, 65, 70];

    /// <summary>What went wrong with a file, in one of the codes.</summary>
    public static HostProblem From(Exception exception, string path)
    {
        if (exception is HostProblem known) return known;
        var code = exception switch
        {
            UnauthorizedAccessException or SecurityException => Denied,
            FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException => IsRootThere(path) ? Gone : Away,
            TimeoutException => Away,
            IOException io when IsFull(io) => Full,
            IOException io when IsAway(io) => Away,
            IOException io when OperatingSystem.IsWindows() && DeniedOnWindows.Contains(io.HResult & 0xFFFF) => Denied,
            IOException when !IsRootThere(path) => Away,
            _ => Failed
        };
        return new HostProblem(code, exception);
    }

    private static bool IsAway(IOException exception) => OperatingSystem.IsWindows() ? AwayOnWindows.Contains(exception.HResult & 0xFFFF) : AwayOnMac.Contains(exception.HResult);

    /// <summary>ERROR_HANDLE_DISK_FULL, ERROR_DISK_FULL, ERROR_DISK_QUOTA_EXCEEDED; ENOSPC, EDQUOT.</summary>
    internal static bool IsFull(Exception? exception) => exception is IOException && (OperatingSystem.IsWindows() ? (exception.HResult & 0xFFFF) is 39 or 112 or 1295 : exception.HResult is 28 or 69);

    /// <summary>The drive, the share or, on a Mac, the volume.</summary>
    internal static bool IsRootThere(string path)
    {
        if (OperatingSystem.IsWindows()) return Directory.Exists(Path.GetPathRoot(path));
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts is not ["Volumes", var volume, ..] || Directory.Exists("/Volumes/" + volume);
    }
}
