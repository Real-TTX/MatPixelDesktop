using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Places;

namespace MatPixelDesktop.Core.Storage;

/// <summary>The files of the connections. Their stamp is the one of the place, so the place itself notices that somebody else has saved.</summary>
public sealed partial class FileStore
{
    /// <summary>How often somebody asks a server whether an open picture is still the same.</summary>
    internal TimeSpan WatchPlaces { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Null for a file nobody else is expected to change: the photo of another app stays as it is.</summary>
    internal TimeSpan? WatchEvery(string id)
    {
        var file = _index.Read().Files.FirstOrDefault(file => file.Id == id);
        return file is null or { Edit: not null } ? null : file.Place is null ? TimeSpan.Zero : WatchPlaces;
    }

    /// <summary>The files a person has chosen at a place.</summary>
    public async Task<IReadOnlyList<PictureFile>> OpenAsync(string connection, IReadOnlyList<string> keys, CancellationToken cancellation) =>
        [.. (await connections.AskAsync(connection, place => place.DescribeAsync(keys, cancellation))).Select(file => Describe(Enter(connection, file)))];

    /// <summary>A new picture at a place; nothing is written yet.</summary>
    public async Task<PictureFile> AnnounceAsync(string connection, string name, string? folder, CancellationToken cancellation) =>
        Describe(Enter(connection, await connections.AskAsync(connection, place => place.AnnounceAsync(name, folder, cancellation))));

    /// <summary>The name of a file at a place; the same one every time.</summary>
    private KnownFile Enter(string connection, PlaceFile file)
    {
        var fresh = _index.Read().Files.FirstOrDefault(IsSame) ?? new KnownFile(NewId(), "");
        var index = _index.Update(index => index with
        {
            Files = index.Files.Any(IsSame) ? [.. index.Files.Select(known => IsSame(known) ? With(known) : known)] : Shorten([.. index.Files, With(fresh)])
        });
        return index.Files.First(IsSame);

        bool IsSame(KnownFile known) => known.Place is { } place && place.Connection == connection && place.Key == file.Key;
        KnownFile With(KnownFile known) => At(known, connection, file) with { Seen = time.GetUtcNow() };
    }

    /// <summary>What the place says now; what it leaves out stays.</summary>
    private static KnownFile At(KnownFile known, string connection, PlaceFile file) => known with
    {
        Place = new KnownPlace(connection, file.Key, file.Name.Length > 0 ? file.Name : known.Place?.Name ?? "", file.Folder.Length > 0 ? file.Folder : known.Place?.Folder ?? "", file.Page ?? known.Place?.Page),
        // The copy that was made belongs to this computer, not to the place.
        Edit = file.Edit is null ? known.Edit : file.Edit with { Copy = known.Edit?.Copy ?? "" },
        Stamp = file.Stamp, Size = Math.Max(0, file.Size)
    };

    private PictureFile DescribeThere(KnownFile file, KnownPlace place)
    {
        var status = connections.Find(place.Connection);
        var name = status?.Name ?? "";
        return new PictureFile(file.Id, place.Name, place.Folder.Length > 0 ? place.Folder : name, file.Stamp, file.Size)
        {
            Place = status is null ? null : new FilePlace(place.Connection, status.Connection.Kind, name, place.Page), Edit = EditOf(file)
        };
    }

    private static FileEdit? EditOf(KnownFile file) => file.Edit is { } edit ? new FileEdit(file.Id, edit.App, edit.Title, edit.Place, edit.Saves, edit.Url) : null;

    private Task<PictureFile> DescribeThereAsync(string id, CancellationToken cancellation) => HeldAsync(id, cancellation, async known =>
    {
        // Nothing of an announced picture is there yet.
        if (known.Stamp.Length == 0) return Describe(known);
        var place = known.Place!;
        var files = await connections.AskAsync(place.Connection, there => there.DescribeAsync([place.Key], cancellation));
        return Describe(Enter(place.Connection, files.FirstOrDefault(file => file.Key == place.Key) ?? throw new HostProblem(HostProblem.Gone)));
    });

    private async Task ReadThereAsync(string id, Func<PictureFile, Stream> begin, bool isUsed, CancellationToken cancellation)
    {
        var place = Find(id).Place!;
        await connections.AskAsync(place.Connection, there => there.ReadAsync(place.Key, file =>
        {
            Enter(place.Connection, file);
            // -1 stays: whoever reads wants to know that nobody has said how much comes.
            return begin(Describe(Find(id)) with { Size = file.Size });
        }, cancellation));
        if (!isUsed) return;
        Keep(id, file => file with { Used = time.GetUtcNow(), Seen = time.GetUtcNow() });
        RecentChanged?.Invoke();
    }

    private async Task<PictureFile> WriteThereAsync(string id, Stream content, long? length, string stamp, CancellationToken cancellation)
    {
        try
        {
            var written = await HeldAsync(id, cancellation, async known =>
            {
                var place = known.Place!;
                var file = await connections.AskAsync(place.Connection, there => there.WriteAsync(place.Key, content, length, stamp, cancellation));
                return Describe(Keep(id, before => At(before, place.Connection, file) with { Used = time.GetUtcNow(), Seen = time.GetUtcNow() }));
            });
            Written?.Invoke(written);
            RecentChanged?.Invoke();
            return written;
        }
        catch (HostProblem problem) when (problem.Code == HostProblem.Changed && problem.File is null)
        {
            // The page wants to know what is there now.
            PictureFile? now = null;
            try { now = await DescribeThereAsync(id, cancellation); }
            catch (HostProblem) { }
            throw new HostProblem(HostProblem.Changed, problem, now, problem.Place);
        }
    }

    private async Task<T> HeldAsync<T>(string id, CancellationToken cancellation, Func<KnownFile, Task<T>> work)
    {
        var gate = _gates.GetOrAdd(id, _ => new SemaphoreSlim(1));
        await gate.WaitAsync(cancellation);
        try { return await work(Find(id)); }
        finally { gate.Release(); }
    }

    /// <summary>Takes the files of a connection from the start page, with their small pictures; the names stay good for whoever connects it again.</summary>
    internal void LeavePlace(string connection)
    {
        foreach (var file in _index.Read().Files.Where(file => file.Place?.Connection == connection)) Forget(PreviewOf(file.Id));
        _index.Update(index => index with { Files = [.. index.Files.Select(file => file.Place?.Connection == connection ? file with { Used = null } : file)] });
        RecentChanged?.Invoke();
    }

    /// <summary>The small picture the place has; null while it is not there to ask.</summary>
    public async Task<byte[]?> PictureThereAsync(string id) =>
        Find(id).Place is { } place && connections.Find(place.Connection)?.State == PlaceState.Ok ? (await connections.AskAsync(place.Connection, there => there.PictureAsync(place.Key, "", CancellationToken.None)))?.Content : null;

    /// <summary>For a place without small pictures: those the editor has made on this computer, as long as the files are the same.</summary>
    /// <summary>What lies in a place, with the small pictures this computer has of it.</summary>
    public async Task<PlaceList> ListAsync(string connection, PlaceQuery query, CancellationToken cancellation)
    {
        var list = await connections.AskAsync(connection, place => place.ListAsync(query, cancellation));
        return list with { Items = WithPreviews(connection, list.Items) };
    }

    /// <summary>The small picture of a file there; null when there is none.</summary>
    public async Task<PlacePicture?> PictureAsync(string connection, string key, string version, CancellationToken cancellation) =>
        await connections.AskAsync(connection, place => place.PictureAsync(key, version, cancellation)) ?? (PreviewThere(connection, key) is { } own ? new PlacePicture(own) : null);

    private IReadOnlyList<PlaceItem> WithPreviews(string connection, IReadOnlyList<PlaceItem> items)
    {
        if (items.All(item => item.Stamp.Length == 0)) return items;
        var known = _index.Read().Files.Where(file => file.Place?.Connection == connection).ToLookup(file => file.Place!.Key);
        return [.. items.Select(item => item.Picture is null && item.Stamp.Length > 0 && known[item.Key].FirstOrDefault(file => file.Stamp == item.Stamp) is { } file && new FileInfo(PreviewOf(file.Id)) is { Exists: true } picture
            ? item with { Picture = picture.LastWriteTimeUtc.Ticks.ToString("x", System.Globalization.CultureInfo.InvariantCulture) } : item)];
    }

    private byte[]? PreviewThere(string connection, string key)
    {
        if (_index.Read().Files.FirstOrDefault(file => file.Place is { } place && place.Connection == connection && place.Key == key) is not { } file) return null;
        try { return File.ReadAllBytes(PreviewOf(file.Id)); }
        catch (IOException) { return null; }
    }

    /// <summary>The small picture for the start page, and for the place, which makes none itself.</summary>
    public async Task SavePreviewAsync(string id, byte[] png, CancellationToken cancellation)
    {
        // An order is none of the start page's pictures.
        if (Find(id) is { Place: null, Edit: not null }) return;
        SavePreview(id, png);
        if (Find(id) is { Place: { } place, Stamp.Length: > 0 }) await connections.AskAsync(place.Connection, there => there.SavePreviewAsync(place.Key, png, cancellation));
    }

    /// <summary>Gives the finished copy to the app the photo belongs to; saving once more replaces that copy.</summary>
    /// <param name="contentType">"image/jpeg" or "image/png".</param>
    public async Task<EditedCopy> SaveCopyAsync(string id, Stream content, long? length, string contentType, CancellationToken cancellation)
    {
        if (Find(id).Edit is not { } edit) throw new HostProblem(HostProblem.Gone);
        var type = contentType == "image/png" ? "png" : "jpg";
        if (!edit.Saves.Contains(type)) throw new HostProblem(HostProblem.Unreadable);
        return await HeldAsync(id, cancellation, async known =>
        {
            if (known.Place is not { } place)
            {
                try { await PhotoOrder.AnswerAsync(known.Path, type, stream => content.CopyToAsync(stream, 1 << 20, cancellation), time.GetUtcNow(), cancellation); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { throw HostProblem.From(exception, known.Path); }
                return new EditedCopy($"{edit.Title}.{type}", edit.Place, null);
            }
            var (result, copy) = await connections.AskAsync(place.Connection, there => (there as ICopyPlace ?? throw new HostProblem(HostProblem.Denied)).SaveCopyAsync(place.Key, known.Edit!.Copy, content, length, contentType, cancellation));
            Keep(id, file => file with { Edit = file.Edit! with { Copy = copy } });
            return result;
        });
    }

    /// <summary>What a connection does with a file besides reading and writing.</summary>
    public Task<T> AskAsync<T>(string id, Func<ILinkPlace, string, Task<T>> work)
    {
        var place = Find(id).Place ?? throw new HostProblem(HostProblem.Denied);
        return connections.AskAsync(place.Connection, there => work(there as ILinkPlace ?? throw new HostProblem(HostProblem.Denied), place.Key));
    }
}
