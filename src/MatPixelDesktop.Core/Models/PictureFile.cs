namespace MatPixelDesktop.Core.Models;

/// <summary>A file as the page knows it: never with its path.</summary>
/// <param name="Id">A name for the path that stays, also over a restart.</param>
/// <param name="Folder">Where it lies, in short and for people.</param>
/// <param name="Stamp">Changes when the content does; empty for a file that is not there yet.</param>
public sealed record PictureFile(string Id, string Name, string Folder, string Stamp, long Size);

/// <summary>What MatPixel remembers of the files it has worked with.</summary>
public sealed record FileIndex
{
    public IReadOnlyList<KnownFile> Files { get; init; } = [];
}

public sealed record KnownFile(string Id, string Path)
{
    /// <summary>When the person opened or saved it last; null for a file that was only named.</summary>
    public DateTimeOffset? Used { get; init; }
    public DateTimeOffset Seen { get; init; }
    /// <summary>What the page was told, and what the disk said at that time.</summary>
    public string Stamp { get; init; } = "";
    public long Size { get; init; }
    public DateTime Written { get; init; }
    /// <summary>SHA-256 of the content; empty while nobody has read all of it. A file that was only touched keeps its stamp by it.</summary>
    public string Hash { get; init; } = "";
}
