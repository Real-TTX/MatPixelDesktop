using MatPixelDesktop.Core.Imaging;

namespace MatPixelDesktop.Core.Storage;

/// <summary>A picture in a folder of the start page.</summary>
public sealed record FolderPicture(string Path, string Name, DateTimeOffset Changed);

/// <summary>A folder the person has connected: the start page shows the newest pictures in it. Mostly a share of a NAS.</summary>
public sealed record PictureFolder(string Path)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(12);

    public string Name => System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(Path)) is { Length: > 0 } name ? name : Path;

    /// <summary>On another computer, or a disk of this one.</summary>
    public bool IsOnNas
    {
        get
        {
            if (Path.StartsWith(@"\\", StringComparison.Ordinal)) return true;
            try
            {
                var full = System.IO.Path.GetFullPath(Path);
                return DriveInfo.GetDrives().Where(drive => full.StartsWith(drive.Name, StringComparison.OrdinalIgnoreCase)).MaxBy(drive => drive.Name.Length)?.DriveType == DriveType.Network;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
        }
    }

    /// <summary>The newest pictures in it, without the folders below. Throws a <see cref="HostProblem"/> when nobody answers.</summary>
    public async Task<IReadOnlyList<FolderPicture>> NewestAsync(int count)
    {
        try
        {
            return await Task.Run(() => (IReadOnlyList<FolderPicture>)[.. new DirectoryInfo(Path).EnumerateFiles().Where(file => !file.Name.StartsWith('.') && !file.Attributes.HasFlag(FileAttributes.Hidden) && PictureTypes.IsPicture(file.Name))
                .OrderByDescending(file => file.LastWriteTimeUtc).Take(count).Select(file => new FolderPicture(file.FullName, file.Name, file.LastWriteTime))]).WaitAsync(Patience);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TimeoutException or System.Security.SecurityException) { throw HostProblem.From(exception, Path); }
    }
}
