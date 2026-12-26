using System.Globalization;
using System.Text;
using System.Text.Json;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Core.Places;

/// <summary>
/// The photos of a MatPhoto server through its API for apps (docs/MATPHOTO-API.md of MatPhoto): the libraries, their albums, the photos in them. A photo comes as MatPhoto shows it, and what a person
/// makes of it goes back as a copy beside it; the photo itself never changes.
/// </summary>
/// <remarks>A key is "library~photo", the one of an album "library~path", written with letters that need no care in an address.</remarks>
public sealed class PhotoPlace : ICopyPlace
{
    private const string Libraries = "/api/apps/v1/libraries", App = "MatPhoto";
    /// <summary>What <see cref="PlaceInfo.Can"/> says when the server gives and takes pictures for an editor.</summary>
    private const string Edits = "edits";
    private const long PictureLimit = 4 * 1024 * 1024;
    private const int PageOfAlbum = 200, PageOfLibrary = 1000;
    /// <summary>A large raw picture takes a while, and the server makes one after the other.</summary>
    private static readonly TimeSpan DevelopPatience = TimeSpan.FromMinutes(5);
    private static readonly string[] Finished = [".jpg", ".jpeg", ".png", ".webp"];

    private readonly PlaceHttp _http;
    private readonly SemaphoreSlim _gate = new(1);
    private volatile bool _givesPictures;
    private IReadOnlyList<Library>? _libraries;
    /// <summary>The albums of the library that is shown.</summary>
    private (string Library, IReadOnlyList<Album> Albums)? _albums;
    /// <summary>The album that is shown, as far as it has been read.</summary>
    private Shelf? _shelf;
    /// <summary>Only for a MatPhoto that cannot tell the photos of one album.</summary>
    private Shown? _all;

    /// <param name="can">What the server could do last time.</param>
    internal PhotoPlace(Uri address, string name, Func<string?> key, IReadOnlyList<string> can)
    {
        _http = new PlaceHttp(address, name, key) { HasSilentRefusals = true };
        _givesPictures = can.Contains(Edits);
    }

    public PlaceAbility Ability { get; } = new(Saves: false, Folders: true, Search: false, Links: false);

    private sealed record Library(string Id, string Name, int PhotoCount, bool CanWrite);
    private sealed record Album(string Path, int PhotoCount);
    private sealed record Media(string Id, string? AlbumPath, string? FileName, string? Kind, long Size, DateTime? TakenDate, DateTimeOffset? Modified, string? Version, string? PictureVersion)
    {
        public bool IsPhoto => Kind == "photo";
    }

    private sealed record OnePhoto(string Id, string? AlbumPath, string? FileName, string? Kind, string? Version, string? PictureVersion, JsonElement? Develop);
    /// <param name="Album">Null from a MatPhoto that does not know the question and answers with the whole library.</param>
    private sealed record Page(IReadOnlyList<Media> Items, string? Next, long Revision, string? Album, int Total);
    private sealed record Changes(IReadOnlyList<Media> Items, IReadOnlyList<string> Deleted, long Revision);

    private sealed record Shelf(string Library, string Path)
    {
        public List<PlaceItem> Items { get; } = [];
        public string? Next { get; set; }
        /// <summary>What the server counts, and how much of it is no photo.</summary>
        public int Counted { get; set; }
        public int Skipped { get; set; }
        public bool IsWhole { get; set; }
        public int Total => IsWhole ? Items.Count : Math.Max(Items.Count + 1, Counted - Skipped);
    }

    private sealed record Shown(string Library)
    {
        public long Revision { get; set; }
        public Dictionary<string, (string Album, PlaceItem Item)> Photos { get; } = [];
    }

    // ---------------------------------------------------------------------------------------- the connection

    public async Task<PlaceInfo> CheckAsync(CancellationToken cancellation)
    {
        await LibrariesAsync(isFresh: true, cancellation);
        // A MatPhoto that knows the question says that it has no such photo, an older one says nothing.
        try { (await _http.SendAsync(HttpMethod.Get, $"{Libraries}/-/media/-/developed", null, cancellation)).Dispose(); }
        catch (HostProblem problem) when (problem.InnerException is PlaceAnswerException answer) { _givesPictures = answer is { Status: 404, Said: not null }; }
        return new PlaceInfo("", _givesPictures ? [Edits] : []);
    }

    /// <summary>MatPhoto has no request for it: the person ends the device there.</summary>
    public Task SignOutAsync(CancellationToken cancellation) => Task.CompletedTask;

    public void Dispose()
    {
        _http.Dispose();
        _gate.Dispose();
    }

    // ---------------------------------------------------------------------------------------- what is there

    public async Task<PlaceList> ListAsync(PlaceQuery query, CancellationToken cancellation)
    {
        await _gate.WaitAsync(cancellation);
        try
        {
            var isFresh = query.Offset == 0;
            var libraries = await LibrariesAsync(isFresh, cancellation);
            if (query.Folder.Length == 0 && libraries.Count != 1) return new PlaceList([], [.. libraries.Skip(query.Offset).Take(query.Limit).Select(library => new PlaceItem(library.Id, library.Name, true, library.PhotoCount))], libraries.Count);
            var (id, path) = query.Folder.Length == 0 ? (libraries[0].Id, null) : FolderOf(query.Folder);
            var shown = libraries.FirstOrDefault(library => library.Id == id) ?? throw new HostProblem(HostProblem.Gone);
            var way = libraries.Count == 1 ? new List<PlaceStep>() : [new PlaceStep(shown.Id, shown.Name)];
            IReadOnlyList<Album> albums = [];
            if (path is null) albums = await AlbumsAsync(id, isFresh, cancellation);
            else way.Add(new PlaceStep(query.Folder, NameOf(path)));
            // Below the albums of a library come the photos that lie in none.
            var folders = albums.Skip(query.Offset).Take(query.Limit).Select(album => new PlaceItem($"{id}~{Coded(album.Path)}", NameOf(album.Path), true, album.PhotoCount)).ToList();
            var (photos, total) = await PhotosAsync(id, path ?? "", isFresh, Math.Max(0, query.Offset - albums.Count), query.Limit - folders.Count, cancellation);
            return new PlaceList(way, [.. folders, .. photos], albums.Count + total);
        }
        finally { _gate.Release(); }
    }

    private async Task<IReadOnlyList<Library>> LibrariesAsync(bool isFresh, CancellationToken cancellation) =>
        !isFresh && _libraries is { } known ? known : _libraries = await _http.GetAsync<List<Library>>(Libraries, cancellation);

    /// <summary>The albums with photos, the newest first; those without a date in their name come after them.</summary>
    private async Task<IReadOnlyList<Album>> AlbumsAsync(string library, bool isFresh, CancellationToken cancellation)
    {
        if (!isFresh && _albums is { } known && known.Library == library) return known.Albums;
        var albums = (await _http.GetAsync<List<Album>>($"{Libraries}/{library}/albums", cancellation)).Where(album => album.Path is { Length: > 0 } && album.PhotoCount > 0).ToList();
        IReadOnlyList<Album> sorted =
        [
            .. albums.Where(album => char.IsAsciiDigit(album.Path[0])).OrderByDescending(album => album.Path, StringComparer.OrdinalIgnoreCase),
            .. albums.Where(album => !char.IsAsciiDigit(album.Path[0])).OrderBy(album => album.Path, StringComparer.CurrentCultureIgnoreCase)
        ];
        _albums = (library, sorted);
        return sorted;
    }

    private async Task<(IReadOnlyList<PlaceItem> Items, int Total)> PhotosAsync(string library, string path, bool isFresh, int offset, int limit, CancellationToken cancellation)
    {
        if (isFresh || _shelf is not { } shelf || shelf.Library != library || shelf.Path != path) shelf = _shelf = new Shelf(library, path);
        // One page at least: it says how many there are.
        while (!shelf.IsWhole && (shelf.Items.Count < offset + limit || shelf.Counted == 0))
        {
            var page = await _http.GetAsync<Page>($"{Libraries}/{library}/media?album={Uri.EscapeDataString(path)}&limit={PageOfAlbum}{(shelf.Next is { } next ? "&cursor=" + Uri.EscapeDataString(next) : "")}", cancellation);
            if (page.Album is null)
            {
                shelf.Items.AddRange(await AllOfAsync(library, path, cancellation));
                shelf.IsWhole = true;
                break;
            }
            shelf.Items.AddRange(page.Items.Where(media => media.IsPhoto).Select(media => ItemOf(library, media)));
            shelf.Skipped += page.Items.Count(media => !media.IsPhoto);
            shelf.Counted = Math.Max(1, page.Total);
            shelf.Next = page.Next;
            shelf.IsWhole = page.Next is null;
        }
        return ([.. shelf.Items.Skip(offset).Take(limit)], shelf.Total);
    }

    /// <summary>The photos of an album at a MatPhoto that only lists a whole library: it is read once and kept in step while its albums are shown.</summary>
    private async Task<IReadOnlyList<PlaceItem>> AllOfAsync(string library, string path, CancellationToken cancellation)
    {
        if (_all?.Library != library)
        {
            var all = new Shown(library);
            string? next = null;
            do
            {
                var page = await _http.GetAsync<Page>($"{Libraries}/{library}/media?limit={PageOfLibrary}{(next is null ? "" : "&cursor=" + Uri.EscapeDataString(next))}", cancellation);
                Take(all, page.Items);
                // What changes while it is read comes with the changes since the first page.
                if (next is null) all.Revision = page.Revision;
                next = page.Next;
            }
            while (next is not null);
            _all = all;
        }
        var shown = _all;
        var changes = await _http.GetAsync<Changes>($"{Libraries}/{library}/changes?since={shown.Revision.ToString(CultureInfo.InvariantCulture)}", cancellation);
        foreach (var id in changes.Deleted) shown.Photos.Remove(id);
        Take(shown, changes.Items);
        shown.Revision = changes.Revision;
        return [.. shown.Photos.Values.Where(photo => photo.Album == path).Select(photo => photo.Item).OrderByDescending(item => item.Changed)];

        void Take(Shown all, IReadOnlyList<Media> media)
        {
            foreach (var item in media.Where(item => item.IsPhoto)) all.Photos[item.Id] = (string.Intern(item.AlbumPath ?? ""), ItemOf(library, item));
        }
    }

    private static PlaceItem ItemOf(string library, Media media) =>
        // The camera knows no time zone: it is the clock of the person.
        new($"{library}~{media.Id}", media.FileName ?? "", false, Changed: media.TakenDate is { } taken ? new DateTimeOffset(DateTime.SpecifyKind(taken, DateTimeKind.Local)) : media.Modified, Size: media.Size, Picture: media.PictureVersion ?? media.Version ?? "0");

    public async Task<PlacePicture?> PictureAsync(string key, string version, CancellationToken cancellation)
    {
        var (library, id) = PhotoOf(key);
        return await _http.PictureAsync($"{Libraries}/{library}/media/{id}/thumb", PictureLimit, cancellation);
    }

    // ---------------------------------------------------------------------------------------- a photo

    public async Task<IReadOnlyList<PlaceFile>> DescribeAsync(IReadOnlyList<string> keys, CancellationToken cancellation)
    {
        var libraries = await LibrariesAsync(isFresh: false, cancellation);
        var files = new List<PlaceFile>();
        foreach (var key in keys) files.Add(await DescribeAsync(key, libraries, cancellation));
        return files;
    }

    private async Task<PlaceFile> DescribeAsync(string key, IReadOnlyList<Library> libraries, CancellationToken cancellation)
    {
        var (library, id) = PhotoOf(key);
        var photo = await _http.GetAsync<OnePhoto>($"{Libraries}/{library}/media/{id}", cancellation);
        if (photo.Kind != "photo") throw new HostProblem(HostProblem.Unreadable);
        var (name, ending) = (Path.GetFileNameWithoutExtension(photo.FileName) ?? "", (Path.GetExtension(photo.FileName) ?? "").ToLowerInvariant());
        // An older MatPhoto has only the file, and not every one can be shown.
        if (!_givesPictures && !Finished.Contains(ending)) throw new HostProblem(HostProblem.Unreadable);
        // As MatPhoto gives it away: the file itself, or a JPEG made of a raw picture or of one that has been developed.
        if (_givesPictures && (!Finished.Contains(ending) || photo.Develop is { ValueKind: JsonValueKind.Object })) ending = ".jpg";
        var album = NameOf(photo.AlbumPath ?? "");
        return new PlaceFile(key, name + ending, album, photo.PictureVersion ?? photo.Version ?? "0", -1, PageOf(id),
            // Nobody can put a copy where they only may look.
            _givesPictures && libraries.Any(item => item.Id == library && item.CanWrite) ? new KnownEdit(App, T($"{name} (bearbeitet)", $"{name} (edited)"), album, ["jpg", "png"], PageOf(id)) : null);
    }

    public async Task ReadAsync(string key, Func<PlaceFile, Stream> begin, CancellationToken cancellation)
    {
        var file = (await DescribeAsync([key], cancellation))[0];
        var (library, id) = PhotoOf(key);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        ending.CancelAfter(DevelopPatience);
        using var answer = await _http.SendAsync(HttpMethod.Get, $"{Libraries}/{library}/media/{id}/{(_givesPictures ? "developed" : "original")}", null, cancellation, ending: ending.Token);
        ending.CancelAfter(Timeout.InfiniteTimeSpan);
        // The page goes by the ending, and only now it is sure.
        var made = answer.Content.Headers.ContentType?.MediaType switch { "image/jpeg" => ".jpg", "image/png" => ".png", "image/webp" => ".webp", _ => null };
        if (made is not null && !(made == ".jpg" && Path.GetExtension(file.Name) == ".jpeg")) file = file with { Name = Path.ChangeExtension(file.Name, made) };
        await _http.CopyAsync(answer, begin(file with { Size = answer.Content.Headers.ContentLength ?? -1 }), cancellation);
    }

    public async Task<(EditedCopy Result, string Copy)> SaveCopyAsync(string key, string copy, Stream content, long? length, string contentType, CancellationToken cancellation)
    {
        var (library, id) = PhotoOf(key);
        using var answer = await _http.UploadAsync(HttpMethod.Post, $"{Libraries}/{library}/media/{id}/edited{(copy.Length > 0 ? "?copy=" + Uri.EscapeDataString(copy) : "")}", content, length, contentType, null, cancellation);
        var made = await _http.ReadAsync<OnePhoto>(answer, cancellation) ?? throw new HostProblem(HostProblem.Failed);
        return (new EditedCopy(made.FileName ?? "", NameOf(made.AlbumPath ?? ""), PageOf(made.Id)), made.Id);
    }

    // Nothing else is written here.
    public Task<PlaceFile> AnnounceAsync(string name, string? folder, CancellationToken cancellation) => throw new HostProblem(HostProblem.Denied);
    public Task<PlaceFile> WriteAsync(string key, Stream content, long? length, string stamp, CancellationToken cancellation) => throw new HostProblem(HostProblem.Denied);
    public Task SavePreviewAsync(string key, byte[] png, CancellationToken cancellation) => Task.CompletedTask;

    // ---------------------------------------------------------------------------------------- names

    /// <summary>"2026.07.14 Sommer am See" of "2026/2026.07.14 Sommer am See"; an album inside another is told with both names.</summary>
    internal static string NameOf(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        // The year is only the drawer.
        return string.Join(" / ", parts is [{ Length: 4 } year, _, ..] && year.All(char.IsAsciiDigit) ? parts[1..] : parts);
    }

    private string PageOf(string id) => new Uri(_http.Address, "/Photos#m" + id).AbsoluteUri;

    private static (string Library, string Photo) PhotoOf(string key) =>
        key.Split('~') is [var library, var photo] && IsId(library) && IsId(photo) ? (library, photo) : throw new HostProblem(HostProblem.Gone);

    private static (string Library, string? Path) FolderOf(string key)
    {
        var parts = key.Split('~');
        if (parts.Length > 2 || !IsId(parts[0])) throw new HostProblem(HostProblem.Gone);
        try { return (parts[0], parts.Length == 1 ? null : Encoding.UTF8.GetString(Convert.FromBase64String(parts[1].Replace('-', '+').Replace('_', '/').PadRight((parts[1].Length + 3) / 4 * 4, '=')))); }
        catch (FormatException exception) { throw new HostProblem(HostProblem.Gone, exception); }
    }

    /// <summary>What comes from the page goes into an address.</summary>
    private static bool IsId(string text) => text.Length is > 0 and <= 64 && text.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_');

    private static string Coded(string path) => Convert.ToBase64String(Encoding.UTF8.GetBytes(path)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
