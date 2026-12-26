using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatPixelDesktop.Tests;

/// <summary>A server of the family on this computer: the sign-in in the browser (MatDesign docs/PLATFORM.md, "Devices"), the keys, and that it can be away.</summary>
internal abstract class FakeServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly HashSet<string> _keys = [];

    protected FakeServer()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options =>
        {
            options.Listen(IPAddress.Loopback, 0);
            options.Limits.MaxRequestBodySize = null;
        });
        builder.Services.AddRoutingCore();
        _app = builder.Build();
        _app.Use(async (http, next) =>
        {
            if (IsAway) { http.Abort(); return; }
            lock (Asked) Asked.Add($"{http.Request.Method} {http.Request.Path}{http.Request.QueryString}");
            await next(http);
        });
        _app.UseRouting();
        MapSignIn(_app);
        Map(_app);
        _app.UseEndpoints(_ => { });
        _app.StartAsync().GetAwaiter().GetResult();
        Address = new Uri(_app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
    }

    public Uri Address { get; }
    public string Name => Address.Authority;
    /// <summary>What the person says in the browser: null while they think.</summary>
    public bool? IsAllowed { get; set; } = true;
    public bool IsAway { get; set; }
    /// <summary>What came with the sign-in.</summary>
    public string Client { get; private set; } = "";
    public string Device { get; private set; } = "";
    public List<string> Asked { get; } = [];
    public int CountOf(string word) { lock (Asked) return Asked.Count(line => line.Contains(word, StringComparison.Ordinal)); }

    public int Connected { get { lock (_keys) return _keys.Count; } }
    /// <summary>Somebody ends the devices of the account.</summary>
    public void EndDevices() { lock (_keys) _keys.Clear(); }

    protected abstract void Map(WebApplication app);

    protected virtual void MapSignIn(WebApplication app)
    {
        app.MapPost("/api/apps/v1/device/start", (JsonElement body) =>
        {
            (Client, Device) = (body.GetProperty("client").GetString()!, body.GetProperty("deviceName").GetString()!);
            return Results.Json(new { deviceCode = "wait", userCode = "WXYZ-1234", verificationUrl = new Uri(Address, "/Account/Devices?code=WXYZ-1234").ToString(), interval = 1, expiresIn = 600 });
        });
        app.MapPost("/api/apps/v1/device/poll", () =>
        {
            if (IsAllowed is not { } isAllowed) return Results.Json(new { code = "authorization_pending" }, statusCode: 202);
            return isAllowed ? Results.Json(new { token = NewKey(), accountName = "Lena" }) : Results.Json(new { code = "access_denied" }, statusCode: 403);
        });
        app.MapPost("/api/apps/v1/device/logout", (HttpContext http) =>
        {
            lock (_keys) return _keys.Remove(KeyOf(http)) ? Results.NoContent() : Results.Json(new { error = "signin" }, statusCode: 401);
        });
    }

    protected string NewKey()
    {
        var key = "mdk_" + Guid.NewGuid().ToString("N");
        lock (_keys) _keys.Add(key);
        return key;
    }

    protected void Forget(HttpContext http) { lock (_keys) _keys.Remove(KeyOf(http)); }
    private static string KeyOf(HttpContext http) => http.Request.Headers.Authorization.ToString() is { Length: > 7 } word ? word[7..] : "";
    protected bool Knows(HttpContext http) { lock (_keys) return _keys.Contains(KeyOf(http)); }

    /// <summary>The requests that need the key.</summary>
    protected RouteGroupBuilder Closed(WebApplication app, string root, Func<IResult> refuse) =>
        app.MapGroup(root).AddEndpointFilter(async (call, next) => Knows(call.HttpContext) ? await next(call) : refuse());

    protected static async Task<byte[]> BytesAsync(HttpContext http)
    {
        using var content = new MemoryStream();
        await http.Request.Body.CopyToAsync(content);
        return content.ToArray();
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();
}

/// <summary>"My pictures" as docs/SERVER.md of MatPixel describes it.</summary>
internal sealed class FakePixel : FakeServer
{
    internal sealed class Picture(string key, string name)
    {
        public string Key { get; } = key;
        public string Name { get; set; } = name;
        public byte[] Content { get; set; } = [];
        public int Version { get; set; }
        public byte[]? Small { get; set; }
        public byte[]? View { get; set; }
        public (bool Download, int? Days)? Link { get; set; }
        public DateTimeOffset Changed { get; set; } = DateTimeOffset.UtcNow;
    }

    private int _next;
    public List<Picture> Pictures { get; } = [];
    public string[] Can { get; set; } = ["pictures", "links", "settings", "edits"];
    public bool IsFull { get; set; }
    /// <summary>The files that are opened: as docs/HOST.md of MatPixel has them; else as its server answers.</summary>
    public bool AnswersWithList { get; set; }
    public List<string> Mails { get; } = [];
    public string Product { get; set; } = "MatPixel";

    public Picture Add(string name, byte[]? content = null, byte[]? small = null)
    {
        var picture = new Picture($"{_next++:0000}abcdefghijklmnopqr", name) { Content = content ?? [1, 2, 3], Version = 1, Small = small, Changed = DateTimeOffset.UtcNow.AddMinutes(-_next) };
        Pictures.Add(picture);
        return picture;
    }

    private Picture? Find(string key) => Pictures.FirstOrDefault(picture => picture.Key == key);
    private object FileOf(Picture picture) => new { id = picture.Key, name = picture.Name, folder = "Meine Bilder", stamp = StampOf(picture), size = picture.Content.Length, place = new { id = "mine", kind = "server", name = "MatPixel", page = $"https://inside.example/Pictures/Edit/{picture.Key}" } };
    private static string StampOf(Picture picture) => picture.Version == 0 ? "" : $"v{picture.Version}";
    private static IResult Refuse(string code, int status, object? file = null) => Results.Json(file is null ? new { error = code } : new { error = code, file }, statusCode: status);

    protected override void Map(WebApplication app)
    {
        var api = Closed(app, "/api/apps/v1", () => Refuse("signin", 401));
        api.MapGet("/capabilities", () => Results.Json(new { product = Product, version = "0.2.0", can = Can, account = new { name = "Lena", email = "lena@example.com" }, space = new { used = 123, of = (long?)null } }));
        api.MapGet("/places/mine/items", (string? q, int? offset, int? limit) =>
        {
            var found = Pictures.Where(picture => picture.Version > 0 && picture.Name.Contains(q ?? "", StringComparison.OrdinalIgnoreCase)).OrderByDescending(picture => picture.Changed).ToList();
            return Results.Json(new
            {
                way = Array.Empty<object>(), total = found.Count,
                items = found.Skip(offset ?? 0).Take(limit ?? 60).Select(picture => new { kind = "file", key = picture.Key, name = picture.Name, changed = picture.Changed, size = picture.Content.Length, picture = picture.Small is null ? null : $"s{picture.Version}" })
            });
        });
        api.MapGet("/places/mine/pictures/{key}", (string key) => Find(key)?.Small is { } small ? Results.Bytes(small, "image/png") : Refuse("gone", 404));
        api.MapPost("/places/mine/open", (JsonElement body) =>
        {
            var files = body.GetProperty("keys").EnumerateArray().Select(key => Find(key.GetString()!)).ToList();
            return files.Contains(null) ? Refuse("gone", 404) : AnswersWithList ? Results.Json(files.Select(file => FileOf(file!))) : Results.Json(new { files = files.Select(file => FileOf(file!)) });
        });
        api.MapPost("/places/mine/save-as", (JsonElement body) =>
        {
            var picture = new Picture($"{_next++:0000}abcdefghijklmnopqr", body.GetProperty("name").GetString() + ".matpixel");
            Pictures.Add(picture);
            return Results.Json(FileOf(picture));
        });
        api.MapGet("/files/{key}", (string key, HttpContext http) =>
        {
            if (Find(key) is not { Version: > 0 } picture) return Refuse("gone", 404);
            http.Response.Headers["X-Stamp"] = StampOf(picture);
            http.Response.Headers["X-Name"] = Uri.EscapeDataString(picture.Name);
            return Results.Bytes(picture.Content);
        });
        api.MapPut("/files/{key}", async (string key, HttpContext http) =>
        {
            if (Find(key) is not { } picture) return Refuse("gone", 404);
            // Before a byte is read, as Kestrel does it with Expect: 100-continue.
            var stamp = http.Request.Headers["X-Stamp"].ToString();
            if (stamp != "*" && stamp != StampOf(picture)) return Refuse("changed", 409, FileOf(picture));
            if (IsFull) return Refuse("full", 507);
            if (picture.Version == 0)
                for (var (number, name) = (2, picture.Name); Pictures.Any(other => other != picture && other.Version > 0 && other.Name == picture.Name); number++) picture.Name = name.Replace(".matpixel", $" ({number}).matpixel");
            picture.Content = await BytesAsync(http);
            (picture.Version, picture.Changed) = (picture.Version + 1, DateTimeOffset.UtcNow);
            return Results.Json(FileOf(picture));
        });
        api.MapPut("/files/{key}/preview", async (string key, HttpContext http) =>
        {
            Find(key)!.Small = await BytesAsync(http);
            return Results.NoContent();
        });
        api.MapPut("/files/{key}/view", async (string key, HttpContext http) =>
        {
            if (http.Request.ContentType is not ("image/jpeg" or "image/png")) return Refuse("unreadable", 422);
            Find(key)!.View = await BytesAsync(http);
            return Results.NoContent();
        });
        object? LinkOf(Picture picture) => picture.Link is { } link ? new { url = $"https://pixel.example.com/v/{picture.Key}", download = link.Download, until = link.Days is { } days ? new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(days) : (DateTimeOffset?)null, mail = true } : null;
        api.MapGet("/files/{key}/link", (string key) => Results.Text(JsonSerializer.Serialize(LinkOf(Find(key)!)), "application/json"));
        api.MapPut("/files/{key}/link", (string key, JsonElement body) =>
        {
            Find(key)!.Link = (body.GetProperty("download").GetBoolean(), body.GetProperty("days").ValueKind == JsonValueKind.Null ? null : body.GetProperty("days").GetInt32());
            return Results.Json(LinkOf(Find(key)!));
        });
        api.MapDelete("/files/{key}/link", (string key) =>
        {
            Find(key)!.Link = null;
            return Results.NoContent();
        });
        api.MapPost("/files/{key}/link/mail", (string key, JsonElement body) =>
        {
            var to = body.GetProperty("to").GetString()!;
            if (!to.Contains('@')) return Refuse("address", 422);
            if (to.StartsWith("lost", StringComparison.Ordinal)) return Refuse("mail", 502);
            Mails.Add($"{to}: {body.GetProperty("text").GetString()}");
            return Results.NoContent();
        });
    }
}
