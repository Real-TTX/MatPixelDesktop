using System.Text.Json.Serialization;

namespace MatPixelDesktop.Core.Models;

/// <summary>A file as the page knows it: never with its path.</summary>
/// <param name="Id">A name for the path that stays, also over a restart.</param>
/// <param name="Folder">Where it lies, in short and for people.</param>
/// <param name="Stamp">Changes when the content does; empty for a file that is not there yet.</param>
public sealed record PictureFile(string Id, string Name, string Folder, string Stamp, long Size)
{
    /// <summary>The connection it lies at; null for a file of this computer or a NAS.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FilePlace? Place { get; init; }

    /// <summary>The photo of another app that wants a finished copy back.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FileEdit? Edit { get; init; }
}

/// <param name="Page">The picture in a browser; null when there is no such address.</param>
public sealed record FilePlace(string Id, string Kind, string Name, string? Page);

/// <param name="Id">The one of the file.</param>
/// <param name="Title">The name the copy gets, without an ending.</param>
/// <param name="Place">The album it goes into.</param>
/// <param name="Saves">"jpg", "png".</param>
/// <param name="Url">Back to the photo in a browser.</param>
public sealed record FileEdit(string Id, string App, string Title, string Place, IReadOnlyList<string> Saves, string? Url);

/// <summary>The copy the other app has now.</summary>
public sealed record EditedCopy(string Name, string Place, string? Url);

/// <summary>What MatPixel remembers of the files it has worked with.</summary>
public sealed record FileIndex
{
    public IReadOnlyList<KnownFile> Files { get; init; } = [];
}

/// <param name="Path">Empty for a file of a connection.</param>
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

    /// <summary>Where a file of a connection lies.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public KnownPlace? Place { get; init; }

    /// <summary>For the photo of another app.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public KnownEdit? Edit { get; init; }

    /// <summary>The name of the file.</summary>
    [JsonIgnore]
    public string Name => Place?.Name ?? (Edit is { Name.Length: > 0 } ? Edit.Name : System.IO.Path.GetFileName(Path));
}

/// <param name="Connection">The id of the connection.</param>
/// <param name="Key">The name of the file there.</param>
/// <param name="Folder">In short and for people; empty when the place itself says it all.</param>
public sealed record KnownPlace(string Connection, string Key, string Name, string Folder, string? Page);

/// <param name="Copy">What the place calls the copy that was saved last; empty before the first one.</param>
public sealed record KnownEdit(string App, string Title, string Place, IReadOnlyList<string> Saves, string? Url, string Copy = "")
{
    /// <summary>What the photo of an order is called; the file itself is only "photo.png".</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Name { get; init; }
}
