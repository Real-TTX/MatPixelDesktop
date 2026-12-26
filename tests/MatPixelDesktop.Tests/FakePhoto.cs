using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace MatPixelDesktop.Tests;

/// <summary>A MatPhoto server: its API for apps as docs/MATPHOTO-API.md of MatPhoto describes it, as far as an editor needs it.</summary>
internal sealed class FakePhoto : FakeServer
{
    internal sealed record Library(string Id, string Name, bool CanWrite = true);

    internal sealed class Media(string id, string library, string album, string name)
    {
        public string Id { get; } = id;
        public string Library { get; } = library;
        public string Album { get; set; } = album;
        public string Name { get; } = name;
        public string Kind { get; init; } = "photo";
        public byte[] Original { get; init; } = Sample.Png(60, 40, SkiaSharp.SKEncodedImageFormat.Jpeg);
        /// <summary>What is shown instead of the file: made of a raw picture, or developed.</summary>
        public byte[]? Developed { get; init; }
        public bool HasDevelopment { get; init; }
        public byte[]? Thumb { get; set; }
        public bool IsStandIn { get; set; }
        public DateTime Taken { get; init; }
        public long Revision { get; set; }
        /// <summary>The photo it was made from.</summary>
        public string? CopyOf { get; init; }
        public byte[]? Saved { get; set; }
    }

    private int _next = 100;
    private long _revision;
    public List<Library> Libraries { get; } = [new("1", "Familienfotos")];
    public List<Media> Items { get; } = [];
    public List<(string Id, long Revision)> Deleted { get; } = [];
    /// <summary>A MatPhoto from before the editor: it does not know the photos of one album, and "developed" and "edited" are addresses no request belongs to.</summary>
    public bool IsOld { get; init; }
    public bool IsFull { get; set; }
    public int PageLimit { get; set; } = 1000;

    public Media Add(string album, string name, string library = "1", string kind = "photo", byte[]? developed = null, bool hasDevelopment = false, byte[]? original = null)
    {
        var number = _next++;
        var media = new Media(number.ToString(CultureInfo.InvariantCulture), library, album, name)
        {
            Kind = kind, Developed = developed, HasDevelopment = hasDevelopment, Taken = new DateTime(2026, 7, 14, 10, 0, 0).AddMinutes(-number), Revision = ++_revision, Thumb = Sample.Png(30, 20, SkiaSharp.SKEncodedImageFormat.Jpeg),
            Original = original ?? Sample.Png(60, 40, SkiaSharp.SKEncodedImageFormat.Jpeg)
        };
        Items.Add(media);
        return media;
    }

    public void Remove(Media media)
    {
        Items.Remove(media);
        Deleted.Add((media.Id, ++_revision));
    }

    public void Move(Media media, string album) => (media.Album, media.Revision) = (album, ++_revision);

    protected override void MapSignIn(WebApplication app)
    {
        app.MapPost("/api/apps/v1/device/start", () => Results.Json(new { deviceCode = "wait", userCode = "WXYZ-1234", verificationUrl = new Uri(Address, "/Connect?code=WXYZ-1234").ToString(), interval = 1, expiresIn = 600 }));
        app.MapPost("/api/apps/v1/device/poll", () => IsAllowed switch
        {
            null => Error(428, "Die App wartet auf die Bestätigung."),
            false => Error(400, "Der Code ist abgelaufen.", "deviceCode"),
            _ => Results.Json(new { token = NewKey(), accountName = "Lena" })
        });
    }

    private static IResult Error(int status, string message, string? field = null) => Results.Json(new { message, field }, statusCode: status);
    private static IResult Nothing() => Error(404, "Das gibt es nicht.");

    private static object Answer(Media media) => new
    {
        id = media.Id, albumPath = media.Album, fileName = media.Name, kind = media.Kind, isRaw = false, size = media.Original.Length, modified = new DateTimeOffset(media.Taken, TimeSpan.Zero), takenDate = media.Taken,
        width = 60, height = 40, version = $"m{media.Revision}", pictureVersion = $"p{media.Revision}", develop = media.HasDevelopment ? new { exposure = 0.5 } : null
    };

    protected override void Map(WebApplication app)
    {
        var api = Closed(app, "/api/apps/v1/libraries", () => Error(401, "Melde dich neu an."));
        api.MapGet("", () => Results.Json(Libraries.Select(library => new { id = library.Id, name = library.Name, photoCount = Items.Count(item => item.Library == library.Id), canWrite = library.CanWrite })));
        api.MapGet("/{lib}/albums", (string lib) => Results.Json(Items.Where(item => item.Library == lib && item.Album.Length > 0).GroupBy(item => item.Album).Select(album => new { path = album.Key, photoCount = album.Count() }).Append(new { path = "2026/2026.01.01 Leer", photoCount = 0 })));
        api.MapGet("/{lib}/media", (string lib, string? album, string? cursor, int? limit) =>
        {
            if (Libraries.All(library => library.Id != lib)) return Nothing();
            if (IsOld) album = null;
            var found = Items.Where(item => item.Library == lib && (album is null || item.Album == album)).OrderByDescending(item => album is null ? default : item.Taken).ToList();
            if (album is { Length: > 0 } && found.Count == 0) return Nothing();
            var start = int.Parse(cursor ?? "0", CultureInfo.InvariantCulture);
            var size = Math.Min(limit ?? 500, PageLimit);
            var next = start + size < found.Count ? (start + size).ToString(CultureInfo.InvariantCulture) : null;
            var items = found.Skip(start).Take(size).Select(Answer);
            return album is null ? Results.Json(new { items, next, revision = _revision }) : Results.Json(new { items, next, revision = _revision, album, total = found.Count });
        });
        api.MapGet("/{lib}/changes", (string lib, long since) => Results.Json(new
        {
            items = Items.Where(item => item.Library == lib && item.Revision > since).Select(Answer), deleted = Deleted.Where(item => item.Revision > since).Select(item => item.Id), albums = Array.Empty<string>(), revision = _revision
        }));
        Media? Find(string lib, string id) => Items.FirstOrDefault(item => item.Library == lib && item.Id == id);
        api.MapGet("/{lib}/media/{id}", (string lib, string id) => Find(lib, id) is { } media ? Results.Json(Answer(media)) : Nothing());
        api.MapGet("/{lib}/media/{id}/thumb", (string lib, string id, HttpContext http) =>
        {
            if (Find(lib, id) is not { Thumb: { } thumb } media) return Nothing();
            if (media.IsStandIn) (http.Response.Headers["X-MatPhoto-Picture"], http.Response.Headers.CacheControl) = ("undeveloped", "no-store");
            return Results.Bytes(thumb, "image/jpeg");
        });
        api.MapGet("/{lib}/media/{id}/original", (string lib, string id) => Find(lib, id) is { } media ? Results.Bytes(media.Original, TypeOf(media.Original)) : Nothing());
        api.MapGet("/{lib}/media/{id}/developed", (string lib, string id) => IsOld ? Results.NotFound() : Find(lib, id) is { Kind: "photo" } media ? Results.Bytes(media.Developed ?? media.Original, TypeOf(media.Developed ?? media.Original)) : Nothing());
        api.MapPost("/{lib}/media/{id}/edited", async (string lib, string id, string? copy, HttpContext http) =>
        {
            if (IsOld) return Results.NotFound();
            if (Find(lib, id) is not { Kind: "photo" } media) return Nothing();
            if (!Libraries.First(library => library.Id == lib).CanWrite) return Error(403, "Du darfst hier nur ansehen.");
            if (IsFull) return Error(507, "Der Speicher ist voll.", "space");
            var content = await BytesAsync(http);
            if (http.Request.ContentType is not ("image/jpeg" or "image/png")) return Error(400, "Das ist kein Bild.", "file");
            var made = Items.FirstOrDefault(item => item.Id == copy && item.CopyOf == media.Id);
            if (made is null) Items.Add(made = new Media((_next++).ToString(CultureInfo.InvariantCulture), lib, media.Album, $"{Path.GetFileNameWithoutExtension(media.Name)} (bearbeitet){(http.Request.ContentType == "image/png" ? ".png" : ".jpg")}") { CopyOf = media.Id });
            (made.Saved, made.Revision) = (content, ++_revision);
            return Results.Json(Answer(made));
        });
    }

    private static string TypeOf(byte[] content) => content[0] switch { 0xff => "image/jpeg", 0x89 => "image/png", _ => "application/octet-stream" };
}
