using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using MatPixelDesktop.Core.Imaging;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Places;
using MatPixelDesktop.Core.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MatPixelDesktop.Core.Editor;

/// <summary>
/// The other end of the editor: an address on this computer that delivers its page and answers its requests (docs/HOST.md of MatPixel, <c>/host/…</c>). It answers nobody who does not have
/// the key the program makes at every start.
/// </summary>
public sealed partial class EditorService : IAsyncDisposable
{
    private const string Cookie = "matpixel-key", Header = "X-MatPixel", StampHeader = "X-Stamp", EnterPath = "/app/enter", PagePath = "/Editor", EventPath = "/host/events";
    private const int PreviewLimit = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly FileExtensionContentTypeProvider ContentTypes = new() { Mappings = { [".mjs"] = "text/javascript", [".wasm"] = "application/wasm", [".ttf"] = "font/ttf", [".otf"] = "font/otf", [".avif"] = "image/avif", [".heic"] = "image/heic", [".heif"] = "image/heif", [PictureTypes.Own] = "application/octet-stream", [".ora"] = "image/openraster", [".psd"] = "image/vnd.adobe.photoshop" } };

    private readonly string _key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly WebContent _web;
    private readonly FileStore _files;
    private readonly Connections _connections;
    private readonly EditorSettings _settings;
    private readonly IEditorHost _host;
    private readonly string _version;
    private readonly FileWatch _watch;
    private readonly CancellationTokenSource _ending = new();
    private readonly Lock _gate = new();
    /// <summary>What no page has heard yet.</summary>
    private readonly List<(string Name, string Data)> _waiting = [];
    private Channel<(string Name, string Data)>? _line;
    private TaskCompletionSource? _closed;
    private WebApplication? _app;
    private string _theme = "system";

    public EditorService(WebContent web, FileStore files, Connections connections, EditorSettings settings, IEditorHost host, string version, TimeSpan? watchEvery = null)
    {
        (_web, _files, _connections, _settings, _host, _version) = (web, files, connections, settings, host, version);
        _watch = new FileWatch(files, file => Tell("changed", new { file }), watchEvery ?? TimeSpan.FromSeconds(3));
        connections.Changed += TellPlaces;
        settings.Taken += TellSettings;
    }

    public int Port { get; private set; }
    private string Origin => $"http://127.0.0.1:{Port}";

    /// <summary>Something nobody expected: for the log.</summary>
    public event Action<Exception>? Failed;

    /// <summary>The page with the key, so that only the program can open it.</summary>
    public Uri Address => new($"{Origin}{EnterPath}?key={_key}");

    /// <summary>Of the texts of the page: "de" or "en".</summary>
    public string Language { get; set; } = "en";

    /// <summary>"light", "dark" or "system".</summary>
    public string Theme
    {
        get => _theme;
        set
        {
            if (_theme == value) return;
            _theme = value;
            // Every page hears of it when it begins to listen: this is only for the one that is there.
            lock (_gate) _line?.Writer.TryWrite(ThemeEvent());
        }
    }

    // ---------------------------------------------------------------------------------------- beginning and end

    /// <returns>False when another program has this port.</returns>
    public async Task<bool> TryStartAsync(int port)
    {
        try
        {
            await ListenAsync(port);
            return true;
        }
        // Taken, or one of those Windows keeps for itself.
        catch (Exception exception) when (exception is IOException or SocketException) { return false; }
    }

    private async Task ListenAsync(int port)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options =>
        {
            options.Listen(IPAddress.Loopback, port);
            options.AddServerHeader = false;
            // A picture with many layers has some hundred megabytes, and a NAS takes its time.
            options.Limits.MaxRequestBodySize = null;
            options.Limits.MinRequestBodyDataRate = options.Limits.MinResponseDataRate = null;
        });
        builder.Services.AddRoutingCore();
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(2));
        builder.Services.AddSingleton<IHostLifetime, NoLifetime>();
        var app = builder.Build();
        var policy = EditorPage.Policy(_web);
        app.Use((http, next) => CheckAsync(http, next, policy));
        app.UseRouting();
        Map(app);
        app.UseEndpoints(_ => { });
        try { await app.StartAsync(); }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
        _app = app;
        Port = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()).Port;
    }

    public async ValueTask DisposeAsync()
    {
        _connections.Changed -= TellPlaces;
        _settings.Taken -= TellSettings;
        await _ending.CancelAsync();
        await _watch.DisposeAsync();
        if (_app is not null) await _app.DisposeAsync();
        _ending.Dispose();
    }

    /// <summary>The usual one of a server catches the signals to end (kill, the end of a session) and stops only itself: MatPixel would go on without its service.</summary>
    private sealed class NoLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------------------- who may ask

    private async Task CheckAsync(HttpContext http, RequestDelegate next, string policy)
    {
        var headers = http.Response.Headers;
        headers.ContentSecurityPolicy = policy;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "same-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
        if (!IsAllowed(http.Request))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        try { await next(http); }
        catch (Exception exception) when (!http.Response.HasStarted && exception is not OperationCanceledException && !http.RequestAborted.IsCancellationRequested)
        {
            var problem = exception as HostProblem ?? new HostProblem(HostProblem.Failed, exception);
            if (problem.Code == HostProblem.Failed) Failed?.Invoke(problem.InnerException ?? problem);
            http.Response.Clear();
            http.Response.StatusCode = problem.Code switch
            {
                _ when exception is JsonException or BadHttpRequestException => StatusCodes.Status400BadRequest,
                HostProblem.Gone => StatusCodes.Status404NotFound,
                HostProblem.Away => StatusCodes.Status503ServiceUnavailable,
                HostProblem.Denied => StatusCodes.Status403Forbidden,
                HostProblem.Changed => StatusCodes.Status409Conflict,
                HostProblem.Unreadable or HostProblem.Address => StatusCodes.Status422UnprocessableEntity,
                HostProblem.SignIn => StatusCodes.Status401Unauthorized,
                HostProblem.Full => StatusCodes.Status507InsufficientStorage,
                HostProblem.Mail => StatusCodes.Status502BadGateway,
                _ => StatusCodes.Status500InternalServerError
            };
            await http.Response.WriteAsJsonAsync(problem.File is { } file ? (object)new { error = problem.Code, file } : new { error = problem.Code }, Json);
        }
        // The page has gone away in the middle of an answer.
        catch (Exception exception) when (exception is OperationCanceledException or IOException or HostProblem) { http.Abort(); }
    }

    /// <summary>Another site's name for this computer (DNS rebinding), a page of another site, another program: none of them has the key, or none is this page.</summary>
    private bool IsAllowed(HttpRequest request)
    {
        if (request.Host.Value != $"127.0.0.1:{Port}") return false;
        if (request.Path == EnterPath) return Same(request.Query["key"].ToString(), _key);
        if (request.Headers["Sec-Fetch-Site"].ToString() is "cross-site" or "same-site" || !Same(request.Cookies[Cookie] ?? "", _key)) return false;
        // A form or a picture of another site cannot carry this header; an EventSource has none at all.
        if (request.Path.StartsWithSegments("/host") && request.Path != EventPath && request.Headers[Header] != "1" && !IsPictureOfPlace(request)) return false;
        return HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || request.Headers.Origin == Origin;
    }

    private static bool Same(string given, string wanted) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(wanted));

    // ---------------------------------------------------------------------------------------- events

    /// <summary>A page listens; without one everything waits until there is one.</summary>
    public bool IsListening { get { lock (_gate) return _line is not null; } }

    public void New() => Tell("new", new { });
    public void Paste() => Tell("paste", new { });
    public void Open(IReadOnlyList<PictureFile> files) => Tell("open", new { files });

    /// <summary>The page puts the open pictures into its storage. False when it has not answered in time.</summary>
    public async Task<bool> CloseAsync(TimeSpan patience)
    {
        var closed = _closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            // Nobody there: nothing is open that has not been stored long ago.
            if (_line is null || !_line.Writer.TryWrite(("close", "{}"))) return true;
        }
        try
        {
            await closed.Task.WaitAsync(patience);
            return true;
        }
        catch (TimeoutException) { return false; }
    }

    private void Tell(string name, object data)
    {
        var line = (name, JsonSerializer.Serialize(data, Json));
        lock (_gate)
        {
            if (_line is not null && _line.Writer.TryWrite(line)) return;
            // Of these only the last one says something.
            if (name is "places" or "settings" or "browse") _waiting.RemoveAll(item => item.Name == name);
            _waiting.Add(line);
        }
    }

    private (string, string) ThemeEvent() => ("theme", JsonSerializer.Serialize(new { theme = _theme }, Json));

    private async Task SendEventsAsync(HttpContext http)
    {
        http.Response.ContentType = "text/event-stream";
        http.Response.Headers.CacheControl = "no-store";
        var line = Channel.CreateUnbounded<(string Name, string Data)>();
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, _ending.Token);
        lock (_gate)
        {
            // One window, one page: the one before has been loaded again or has crashed.
            _line?.Writer.TryComplete();
            _line = line;
            line.Writer.TryWrite(ThemeEvent());
            foreach (var waiting in _waiting) line.Writer.TryWrite(waiting);
            _waiting.Clear();
        }
        try
        {
            await http.Response.WriteAsync("retry: 500\n\n", ending.Token);
            await http.Response.Body.FlushAsync(ending.Token);
            await foreach (var (name, data) in line.Reader.ReadAllAsync(ending.Token))
            {
                await http.Response.WriteAsync($"event: {name}\ndata: {data}\n\n", ending.Token);
                await http.Response.Body.FlushAsync(ending.Token);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException) { }
        finally
        {
            lock (_gate)
            {
                if (_line == line) _line = null;
                // What has not gone out yet belongs to the next page.
                while (line.Reader.TryRead(out var left))
                    if (left.Name is "open" or "new" or "paste" or "browse") _waiting.Add(left);
            }
        }
    }

    // ---------------------------------------------------------------------------------------- answers

    private sealed record OpenBody(bool AsLayer);
    private sealed record SaveBody(string? Name, string? Type);
    private sealed record StateFile(string? Id, string? Stamp);
    private sealed record StateBody(string? Name, int Pictures, int Unsaved, bool Busy, IReadOnlyList<StateFile>? Files);
    private sealed record ShowBody(string? Page);

    private static async Task<T> BodyAsync<T>(HttpContext http) => await http.Request.ReadFromJsonAsync<T>(Json, http.RequestAborted) ?? throw new JsonException();

    private static async Task<byte[]> BytesAsync(HttpContext http, int limit = int.MaxValue)
    {
        if (http.Request.ContentLength > limit) throw new HostProblem(HostProblem.Unreadable);
        using var content = new MemoryStream((int)(http.Request.ContentLength ?? 0));
        await http.Request.Body.CopyToAsync(content, http.RequestAborted);
        return content.Length > limit ? throw new HostProblem(HostProblem.Unreadable) : content.Length == content.Capacity ? content.GetBuffer() : content.ToArray();
    }

    private static async Task<byte[]> PngAsync(HttpContext http)
    {
        var png = await BytesAsync(http);
        return png.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? png : throw new HostProblem(HostProblem.Unreadable);
    }

    /// <summary>Results.Json would answer nothing at all for null.</summary>
    private static IResult Answer(object? value) => Results.Text(JsonSerializer.Serialize(value, Json), "application/json");

    private void Map(WebApplication app)
    {
        app.MapGet(EnterPath, (HttpContext http) =>
        {
            http.Response.Cookies.Append(Cookie, _key, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true });
            http.Response.Headers.CacheControl = "no-store";
            return Results.LocalRedirect(PagePath);
        });
        app.MapGet(PagePath, (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Text(EditorPage.Make(_web, _version, new HostInfo("MatPixel", HostInfo.System, Pictures.Reads, Pictures.Writes, ["head", "tools", "side", "values", "dialogs"]), _theme, Language), "text/html; charset=utf-8");
        });
        // The other pages of MatPixel are those of a server. An answer without content leaves the editor where it is.
        app.MapGet("/", () =>
        {
            _host.Show(HostPage.Home);
            return Results.NoContent();
        });
        MapFiles(app);
        MapPictures(app);
        MapPlaces(app);
        MapLinks(app);
        MapSettings(app);
        MapHead(app);
        MapForms(app);
        app.MapGet(EventPath, (Delegate)SendEventsAsync);
        app.MapPost("/host/state", async (HttpContext http) =>
        {
            var body = await BodyAsync<StateBody>(http);
            _watch.Watch((body.Files ?? []).Where(file => file is { Id: not null, Stamp: not null }).Select(file => (file.Id!, file.Stamp!)));
            _host.Report(new EditorState { Name = body.Name ?? "", Pictures = Math.Max(0, body.Pictures), Unsaved = Math.Max(0, body.Unsaved), IsBusy = body.Busy });
            return Results.NoContent();
        });
        app.MapPost("/host/show", async (HttpContext http) =>
        {
            _host.Show((await BodyAsync<ShowBody>(http)).Page switch { "home" => HostPage.Home, "settings" => HostPage.Settings, "about" => HostPage.About, _ => throw new JsonException() });
            return Results.NoContent();
        });
        app.MapPost("/host/closed", () =>
        {
            _closed?.TrySetResult();
            return Results.NoContent();
        });
        app.MapMethods("/{**file}", [HttpMethods.Get, HttpMethods.Head], File);
    }

    private void MapFiles(WebApplication app)
    {
        app.MapPost("/host/open", async (HttpContext http) =>
        {
            var paths = await _host.PickToOpenAsync((await BodyAsync<OpenBody>(http)).AsLayer);
            var files = new List<PictureFile>();
            foreach (var path in paths) files.Add(await _files.OpenAsync(path, http.RequestAborted));
            return Answer(files);
        });
        app.MapPost("/host/save-as", async (HttpContext http) =>
        {
            var body = await BodyAsync<SaveBody>(http);
            if (body.Type is null || !PictureTypes.Written.ContainsKey(body.Type)) throw new JsonException();
            return Answer(await _host.PickToSaveAsync(FileName(body.Name), body.Type) is { } path ? await _files.DescribeNewAsync(path, http.RequestAborted) : null);
        });
        app.MapGet("/host/files/{id}", async (string id, HttpContext http) =>
        {
            await _files.ReadAsync(id, file =>
            {
                http.Response.ContentType = ContentTypes.TryGetContentType(file.Name, out var type) ? type : "application/octet-stream";
                if (file.Size >= 0) http.Response.ContentLength = file.Size;
                http.Response.Headers.CacheControl = "no-store";
                http.Response.Headers[StampHeader] = file.Stamp;
                http.Response.Headers["X-Name"] = Uri.EscapeDataString(file.Name);
                return http.Response.Body;
            }, http.RequestAborted);
        });
        app.MapGet("/host/files/{id}/picture", async (string id, HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Bytes(await Pictures.ToPngAsync(await _files.ReadAllAsync(id, http.RequestAborted), http.RequestAborted), "image/png");
        });
        app.MapPut("/host/files/{id}", async (string id, HttpContext http) =>
        {
            try { return Answer(await _files.WriteAsync(id, http.Request.Body, http.Request.Headers[StampHeader].ToString(), http.RequestAborted)); }
            catch (HostProblem problem) when (problem.Code == HostProblem.Changed)
            {
                _watch.Refused(id);
                throw;
            }
        });
        app.MapPut("/host/files/{id}/preview", async (string id, HttpContext http) =>
        {
            var png = await PngAsync(http);
            if (png.Length > PreviewLimit) throw new HostProblem(HostProblem.Unreadable);
            await _files.SavePreviewAsync(id, png, http.RequestAborted);
            return Results.NoContent();
        });
    }

    private void MapPictures(WebApplication app)
    {
        app.MapPost("/host/encode", async (string type, int? quality, HttpContext http) =>
        {
            var png = await PngAsync(http);
            return Results.Bytes(await Task.Run(() => Pictures.Encode(png, type, quality ?? 90)), "image/" + type);
        });
        app.MapGet("/host/clipboard", async (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return await _host.ReadClipboardAsync() is { } png ? Results.Bytes(png, "image/png") : Results.NoContent();
        });
        app.MapPut("/host/clipboard", async (HttpContext http) =>
        {
            await _host.WriteClipboardAsync(await PngAsync(http));
            return Results.NoContent();
        });
        app.MapGet("/host/fonts", async () => Answer(await Task.Run(Fonts.Families)));
    }

    /// <summary>What the page calls a picture, as the name of a file on every system.</summary>
    public static string FileName(string? name)
    {
        var clean = string.Concat((name ?? "").Trim().Select(letter => letter < ' ' || "<>:\"/\\|?*".Contains(letter) ? '-' : letter)).TrimEnd('.', ' ');
        return clean.Length == 0 ? T("Unbenannt", "Untitled") : clean[..Math.Min(clean.Length, 120)];
    }

    /// <summary>Everything below wwwroot of MatPixel.</summary>
    private IResult File(HttpContext http)
    {
        var name = http.Request.Path.Value!.TrimStart('/');
        if (_web.TagOf(name) is not { } tag)
        {
            // A link to a page of the server would leave the editor: it stays instead.
            return http.Request.Headers["Sec-Fetch-Mode"] == "navigate" ? Results.NoContent() : Results.NotFound();
        }
        http.Response.Headers.ETag = $"\"{tag}\"";
        http.Response.Headers.CacheControl = http.Request.Query["v"] == tag ? "private, max-age=31536000, immutable" : "private, no-cache";
        if (http.Request.Headers.IfNoneMatch.ToString() == $"\"{tag}\"") return Results.StatusCode(StatusCodes.Status304NotModified);
        return _web.Read(name) is { } content ? Results.Bytes(content, ContentTypes.TryGetContentType(name, out var type) ? type : "application/octet-stream") : Results.NotFound();
    }
}
