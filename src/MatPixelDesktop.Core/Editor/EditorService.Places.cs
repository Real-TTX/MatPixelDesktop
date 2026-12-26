using System.Net.Http.Headers;
using System.Text.Json;
using MatPixelDesktop.Core.Imaging;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Places;
using MatPixelDesktop.Core.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace MatPixelDesktop.Core.Editor;

/// <summary>The part of docs/HOST.md about the places: what lies there, links, copies for other apps, and the settings of the editor.</summary>
public sealed partial class EditorService
{
    private const int MostItems = 200, ViewLimit = 32 * 1024 * 1024;
    /// <summary>The links the places have given: they may have another address than the connection.</summary>
    private readonly HashSet<string> _links = [];

    private sealed record KeysBody(IReadOnlyList<string>? Keys);
    private sealed record AnnounceBody(string? Name, string? Folder);
    private sealed record LinkBody(bool Download, int? Days);
    private sealed record MailBody(string? To, string? Text);
    private sealed record VisitBody(string? Url);
    private sealed record SettingsBody(JsonElement Value);

    /// <summary>A picture in the page cannot carry the header; the cookie with the key protects it.</summary>
    private static bool IsPictureOfPlace(HttpRequest request) =>
        HttpMethods.IsGet(request.Method) && request.Path.Value!.Split('/') is ["", "host", "places", { Length: > 0 }, "pictures", { Length: > 0 }];

    /// <summary>Shows the Open dialog of the page at a place.</summary>
    public void Browse(string place) => Tell("browse", new { place });

    private void TellPlaces() => Tell("places", new { });
    private void TellSettings(EditorSettings.Kept kept) => Tell("settings", new { value = kept.Value, stamp = kept.Stamp });

    private void MapPlaces(WebApplication app)
    {
        app.MapGet("/host/places", () =>
        {
            _connections.LookAgain();
            return Answer(new
            {
                places = _connections.All.Select(place => new
                {
                    id = place.Connection.Id, kind = place.Connection.Kind, name = place.Name, state = place.State,
                    saves = place.Ability.Saves, folders = place.Ability.Folders, search = place.Ability.Search, links = place.Ability.Links
                })
            });
        });
        app.MapGet("/host/places/{place}/items", async (string place, string? folder, string? q, int? offset, int? limit, HttpContext http) =>
        {
            var query = new PlaceQuery(folder ?? "", (q ?? "").Trim(), Math.Max(0, offset ?? 0), Math.Clamp(limit ?? 60, 1, MostItems));
            var list = await _connections.AskAsync(place, there => there.ListAsync(query, http.RequestAborted));
            return Answer(new
            {
                way = list.Way,
                items = _files.WithPreviews(place, list.Items).Select(item => item.IsFolder
                    ? (object)new { kind = "folder", key = item.Key, name = item.Name, count = item.Count }
                    : new { kind = "file", key = item.Key, name = item.Name, changed = item.Changed?.UtcDateTime, size = item.Size, picture = item.Picture }),
                total = list.Total
            });
        });
        app.MapGet("/host/places/{place}/pictures/{key}", async (string place, string key, string? v, HttpContext http) =>
        {
            var picture = await _connections.AskAsync(place, there => there.PictureAsync(key, v ?? "", http.RequestAborted)) ?? (_files.PreviewThere(place, key) is { } own ? new PlacePicture(own) : null);
            // What a server sends is shown as a picture or not at all.
            if (picture is null || Pictures.TypeOf(picture.Content) is not { } type) return Results.NotFound();
            http.Response.Headers.CacheControl = v is { Length: > 0 } && picture.IsLasting ? "private, max-age=31536000, immutable" : "no-store";
            return Results.Bytes(picture.Content, type);
        });
        app.MapPost("/host/places/{place}/open", async (string place, HttpContext http) =>
        {
            var keys = (await BodyAsync<KeysBody>(http)).Keys is { Count: > 0 and <= MostItems } some && some.All(key => key is { Length: > 0 }) ? some : throw new JsonException();
            return Answer(await _files.OpenAsync(place, keys, http.RequestAborted));
        });
        app.MapPost("/host/places/{place}/save-as", async (string place, HttpContext http) =>
        {
            var body = await BodyAsync<AnnounceBody>(http);
            return Answer(await _files.AnnounceAsync(place, FileName(body.Name), body.Folder is { Length: > 0 } folder ? folder : null, http.RequestAborted));
        });
        app.MapPost("/host/visit", async (HttpContext http) =>
        {
            var url = (await BodyAsync<VisitBody>(http)).Url;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsOfPlace(uri)) throw new HostProblem(HostProblem.Denied);
            _host.Visit(uri);
            return Results.NoContent();
        });
    }

    private bool IsOfPlace(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp || uri.UserInfo.Length > 0) return false;
        lock (_links) if (_links.Contains(uri.AbsoluteUri)) return true;
        return _connections.All.Any(place => new Uri(place.Connection.Address).GetLeftPart(UriPartial.Authority) == uri.GetLeftPart(UriPartial.Authority));
    }

    private void MapLinks(WebApplication app)
    {
        app.MapPut("/host/files/{id}/view", async (string id, HttpContext http) =>
        {
            var type = PictureTypeOf(http);
            var picture = await BytesAsync(http, ViewLimit);
            await _files.AskAsync(id, async (place, key) =>
            {
                await place.SaveViewAsync(key, picture, type, http.RequestAborted);
                return true;
            });
            return Results.NoContent();
        });
        app.MapGet("/host/files/{id}/link", async (string id, HttpContext http) => Answer(Told(await _files.AskAsync(id, (place, key) => place.LinkAsync(key, http.RequestAborted)))));
        app.MapPut("/host/files/{id}/link", async (string id, HttpContext http) =>
        {
            var body = await BodyAsync<LinkBody>(http);
            if (body.Days is < 1) throw new JsonException();
            return Answer(Told(await _files.AskAsync(id, async (place, key) => (PlaceLink?)await place.SaveLinkAsync(key, body.Download, body.Days, http.RequestAborted))));
        });
        app.MapDelete("/host/files/{id}/link", async (string id, HttpContext http) =>
        {
            await _files.AskAsync(id, async (place, key) =>
            {
                await place.DeleteLinkAsync(key, http.RequestAborted);
                return true;
            });
            return Results.NoContent();
        });
        app.MapPost("/host/files/{id}/link/mail", async (string id, HttpContext http) =>
        {
            var body = await BodyAsync<MailBody>(http);
            await _files.AskAsync(id, async (place, key) =>
            {
                await place.MailLinkAsync(key, body.To ?? "", body.Text ?? "", http.RequestAborted);
                return true;
            });
            return Results.NoContent();
        });
    }

    private PlaceLink? Told(PlaceLink? link)
    {
        if (link is not null && Uri.TryCreate(link.Url, UriKind.Absolute, out var uri))
            lock (_links) _links.Add(uri.AbsoluteUri);
        return link;
    }

    private void MapSettings(WebApplication app)
    {
        app.MapPut("/host/edits/{id}", async (string id, HttpContext http) =>
            Answer(await _files.SaveCopyAsync(id, http.Request.Body, http.Request.ContentLength, PictureTypeOf(http), http.RequestAborted)));
        app.MapGet("/host/settings", (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var kept = _settings.Read();
            return Answer(new { value = kept.Value, stamp = kept.Stamp });
        });
        app.MapPut("/host/settings", async (HttpContext http) =>
        {
            // The frame around the value takes a few letters.
            var body = JsonSerializer.Deserialize<SettingsBody>(await BytesAsync(http, EditorSettings.Limit + 64), Json);
            if (body is not { Value.ValueKind: JsonValueKind.Object }) throw new JsonException();
            return Answer(new { stamp = _settings.Save(body.Value) });
        });
    }

    /// <summary>"image/jpeg" or "image/png".</summary>
    private static string PictureTypeOf(HttpContext http) =>
        MediaTypeHeaderValue.TryParse(http.Request.ContentType, out var type) && type.MediaType is "image/jpeg" or "image/png" ? type.MediaType : throw new HostProblem(HostProblem.Unreadable);
}
