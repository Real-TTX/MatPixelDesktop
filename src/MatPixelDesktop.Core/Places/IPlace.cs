using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Core.Places;

/// <summary>
/// Where pictures lie besides the folders of this computer: at a MatPixel server, in the Drive of MatCloud, in MatPhoto. Every one names its files with keys of its own; what goes wrong is a
/// <see cref="Storage.HostProblem"/> with the codes of docs/HOST.md of MatPixel. Any thread.
/// </summary>
public interface IPlace : IDisposable
{
    PlaceAbility Ability { get; }

    /// <summary>Asks whether the place answers and knows this computer.</summary>
    Task<PlaceInfo> CheckAsync(CancellationToken cancellation);

    Task<PlaceList> ListAsync(PlaceQuery query, CancellationToken cancellation);

    /// <summary>The small picture of a file; null when there is none.</summary>
    /// <param name="version">The <see cref="PlaceItem.Picture"/> of the list, or empty.</param>
    Task<PlacePicture?> PictureAsync(string key, string version, CancellationToken cancellation);

    /// <summary>The files as they are now, in the order of the keys.</summary>
    Task<IReadOnlyList<PlaceFile>> DescribeAsync(IReadOnlyList<string> keys, CancellationToken cancellation);

    /// <summary>Gives the content away piece by piece.</summary>
    /// <param name="begin">Told what comes, before the first piece.</param>
    Task ReadAsync(string key, Func<PlaceFile, Stream> begin, CancellationToken cancellation);

    /// <summary>A name for a new picture; nothing is written yet, and its stamp is empty.</summary>
    /// <param name="name">Without an ending.</param>
    Task<PlaceFile> AnnounceAsync(string name, string? folder, CancellationToken cancellation);

    /// <param name="length">Of the content; null when nobody knows.</param>
    /// <param name="stamp">The one the page knows, empty for an announced picture, "*" to write in every case.</param>
    /// <returns>The file with its new stamp; an announced picture has its real key now.</returns>
    Task<PlaceFile> WriteAsync(string key, Stream content, long? length, string stamp, CancellationToken cancellation);

    /// <summary>The small picture the editor has made; a place that makes its own does nothing.</summary>
    Task SavePreviewAsync(string key, byte[] png, CancellationToken cancellation);

    /// <summary>The place forgets this computer.</summary>
    Task SignOutAsync(CancellationToken cancellation);
}

/// <summary>A place that can show a picture to whoever has a link.</summary>
public interface ILinkPlace : IPlace
{
    Task SaveViewAsync(string key, byte[] picture, string contentType, CancellationToken cancellation);
    Task<PlaceLink?> LinkAsync(string key, CancellationToken cancellation);
    Task<PlaceLink> SaveLinkAsync(string key, bool isDownload, int? days, CancellationToken cancellation);
    Task DeleteLinkAsync(string key, CancellationToken cancellation);
    Task MailLinkAsync(string key, string to, string text, CancellationToken cancellation);
}

/// <summary>A place whose pictures stay as they are and that takes a finished copy instead.</summary>
public interface ICopyPlace : IPlace
{
    /// <param name="copy">The copy this one takes the place of; empty for the first.</param>
    /// <returns>What came of it, and what the place calls the copy.</returns>
    Task<(EditedCopy Result, string Copy)> SaveCopyAsync(string key, string copy, Stream content, long? length, string contentType, CancellationToken cancellation);
}

/// <param name="Saves">A picture of MatPixel can be put there.</param>
/// <param name="Links">A picture there can get a link.</param>
public sealed record PlaceAbility(bool Saves, bool Folders, bool Search, bool Links);

/// <param name="Account">The person there, for the list of the connections.</param>
/// <param name="Can">What the program shows only when the server has it.</param>
public sealed record PlaceInfo(string Account, IReadOnlyList<string> Can);

public sealed record PlaceQuery(string Folder = "", string Search = "", int Offset = 0, int Limit = 60);

public sealed record PlaceStep(string Key, string Name);

/// <param name="IsLasting">False for a picture that only stands in for the right one: nobody keeps it.</param>
public sealed record PlacePicture(byte[] Content, bool IsLasting = true);

/// <param name="Way">From the top down to the folder itself.</param>
public sealed record PlaceList(IReadOnlyList<PlaceStep> Way, IReadOnlyList<PlaceItem> Items, int Total);

/// <param name="Count">How much is in a folder; null when the place does not say.</param>
/// <param name="Picture">A word that changes with the small picture; null when there is none.</param>
public sealed record PlaceItem(string Key, string Name, bool IsFolder, int? Count = null, DateTimeOffset? Changed = null, long Size = 0, string? Picture = null)
{
    /// <summary>Of a place without small pictures: the one of this computer is shown as long as the file has this stamp.</summary>
    public string Stamp { get; init; } = "";
}

/// <param name="Folder">In short and for people; empty when the place itself says it all.</param>
/// <param name="Page">The picture in a browser.</param>
/// <param name="Size">-1 when the place does not say.</param>
public sealed record PlaceFile(string Key, string Name, string Folder, string Stamp, long Size, string? Page = null, KnownEdit? Edit = null);

/// <param name="Until">The last day; null for a link without an end.</param>
/// <param name="Mail">The server can send it.</param>
public sealed record PlaceLink(string Url, bool Download, DateTimeOffset? Until, bool Mail);
