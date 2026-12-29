using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Core.Places;

/// <summary>
/// The requests to one server with the key of this computer. What goes wrong is a <see cref="HostProblem"/>. A picture of some hundred megabytes over a slow line takes its time: a request ends when
/// nothing moves any more, not after a fixed time.
/// </summary>
/// <param name="address">Where the server is, without a path.</param>
/// <param name="name">For the sentences: "pixel.example.com".</param>
/// <param name="key">Read when it is needed first: on a Mac that asks the keychain.</param>
internal sealed class PlaceHttp(Uri address, string name, Func<string?> key) : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    /// <summary>What a server may say itself; the rest follows from the status.</summary>
    private static readonly HashSet<string> Known = [HostProblem.Gone, HostProblem.Away, HostProblem.Denied, HostProblem.Changed, HostProblem.Unreadable, HostProblem.SignIn, HostProblem.Full, HostProblem.Address, HostProblem.Mail];
    /// <summary>"0.2.57".</summary>
    public static readonly string ProgramVersion = System.Version.TryParse(typeof(PlaceHttp).Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version, out var version) ? version.ToString(3) : "0.0.0";
    /// <summary>"MatPixel/0.2.57 (windows)".</summary>
    public static readonly string UserAgent = $"MatPixel/{ProgramVersion} ({(OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsLinux() ? "linux" : "windows")})";

    private readonly HttpClient _http = new(NewHandler()) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly Lazy<string?> _key = new(key);

    public Uri Address => address;
    /// <summary>How long a server may be silent.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>After a large picture has arrived there, before the server has put it away.</summary>
    public TimeSpan UploadPatience { get; init; } = TimeSpan.FromMinutes(5);
    /// <summary>What every request tells besides the key.</summary>
    public (string Name, string Value)? Header { get; init; }
    /// <summary>A server that says 401 to a request it does not know: then only one with a reason means the key.</summary>
    public bool HasSilentRefusals { get; init; }

    internal static SocketsHttpHandler NewHandler() => new()
    {
        // The key goes to this server and to no other.
        AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10), PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        // The server may say no before a large picture is on its way.
        Expect100ContinueTimeout = TimeSpan.FromSeconds(5), ActivityHeadersPropagator = null
    };

    public Task<T> GetAsync<T>(string path, CancellationToken cancellation) => GetAsync<T>(HttpMethod.Get, path, null, cancellation);
    public async Task<T> GetAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellation) => await ReadAsync<T>(method, path, body, cancellation) ?? throw NoServer();

    /// <returns>Null when the server answered <c>null</c>.</returns>
    public async Task<T?> ReadAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellation)
    {
        using var answer = await SendAsync(method, path, body is null ? null : JsonContent.Create(body, options: Json), cancellation);
        return await ReadAsync<T>(answer, cancellation);
    }

    public async Task<T?> ReadAsync<T>(HttpResponseMessage answer, CancellationToken cancellation)
    {
        try { return await answer.Content.ReadFromJsonAsync<T>(Json, cancellation).WaitAsync(Patience, cancellation); }
        catch (JsonException exception) { throw NoServer(exception); }
        catch (Exception exception) when (exception is IOException or HttpRequestException or TimeoutException) { throw Away(exception); }
    }

    /// <summary>A part of an answer.</summary>
    public T Read<T>(JsonElement part)
    {
        try { return part.Deserialize<T>(Json) ?? throw NoServer(); }
        catch (JsonException exception) { throw NoServer(exception); }
    }

    public async Task DoAsync(HttpMethod method, string path, object? body, CancellationToken cancellation) =>
        (await SendAsync(method, path, body is null ? null : JsonContent.Create(body, options: Json), cancellation)).Dispose();

    /// <summary>A small picture; null when there is none.</summary>
    public async Task<PlacePicture?> PictureAsync(string path, long limit, CancellationToken cancellation)
    {
        try
        {
            using var answer = await SendAsync(HttpMethod.Get, path, null, cancellation);
            if (answer.StatusCode == HttpStatusCode.NoContent || answer.Content.Headers.ContentLength > limit) return null;
            var content = new MemoryStream();
            await CopyAsync(answer, content, cancellation);
            return content.Length > limit ? null : new PlacePicture(content.ToArray(), answer.Headers.CacheControl?.NoStore != true);
        }
        catch (HostProblem problem) when (problem.Code == HostProblem.Gone) { return null; }
    }

    /// <summary>The body of an answer, piece by piece.</summary>
    public async Task CopyAsync(HttpResponseMessage answer, Stream target, CancellationToken cancellation)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var buffer = ArrayPool<byte>.Shared.Rent(1 << 18);
        try
        {
            var source = await answer.Content.ReadAsStreamAsync(cancellation);
            while (true)
            {
                int count;
                ending.CancelAfter(Patience);
                try { count = await source.ReadAsync(buffer, ending.Token); }
                catch (OperationCanceledException exception) when (!cancellation.IsCancellationRequested) { throw Away(exception); }
                catch (Exception exception) when (exception is IOException or HttpRequestException) { throw Away(exception); }
                ending.CancelAfter(Timeout.InfiniteTimeSpan);
                if (count == 0) return;
                await target.WriteAsync(buffer.AsMemory(0, count), cancellation);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    /// <summary>Sends a file without holding it in memory.</summary>
    public async Task<HttpResponseMessage> UploadAsync(HttpMethod method, string path, Stream content, long? length, string contentType, string? stamp, CancellationToken cancellation)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        ending.CancelAfter(UploadPatience);
        // Every piece that goes out shows that the line is alive.
        var body = new StreamContent(new Moving(content, () => ending.CancelAfter(UploadPatience)), 1 << 18) { Headers = { ContentType = new MediaTypeHeaderValue(contentType), ContentLength = length } };
        return await SendAsync(method, path, body, cancellation, request =>
        {
            request.Headers.ExpectContinue = true;
            if (stamp is not null) request.Headers.TryAddWithoutValidation("X-Stamp", stamp);
        }, ending.Token);
    }

    /// <exception cref="HostProblem">For every answer that is not good.</exception>
    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken cancellation, Action<HttpRequestMessage>? change = null, CancellationToken? ending = null)
    {
        using var body = content;
        if (await Task.Run(() => _key.Value, cancellation) is not { Length: > 0 } secret) throw new HostProblem(HostProblem.SignIn, place: name);
        using var request = new HttpRequestMessage(method, new Uri(address, path)) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        request.Headers.AcceptLanguage.ParseAdd(Infrastructure.CoreLanguage.IsGerman ? "de" : "en");
        if (Header is var (word, value)) request.Headers.TryAddWithoutValidation(word, value);
        change?.Invoke(request);
        using var own = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        if (ending is null) own.CancelAfter(Patience);
        HttpResponseMessage answer;
        try { answer = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ending ?? own.Token); }
        catch (OperationCanceledException exception) when (!cancellation.IsCancellationRequested) { throw Away(exception); }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            // The one who sends the picture has gone away, not the server.
            cancellation.ThrowIfCancellationRequested();
            throw Away(exception);
        }
        if (answer.IsSuccessStatusCode) return answer;
        using (answer) throw await ProblemAsync(answer, cancellation);
    }

    private sealed record Refusal(string? Error, string? Message);

    private async Task<HostProblem> ProblemAsync(HttpResponseMessage answer, CancellationToken cancellation)
    {
        Refusal? said = null;
        if (answer.Content.Headers.ContentType?.MediaType == "application/json")
        {
            try { said = await answer.Content.ReadFromJsonAsync<Refusal>(Json, cancellation).WaitAsync(Patience, cancellation); }
            catch (Exception exception) when (exception is JsonException or IOException or HttpRequestException or TimeoutException) { }
        }
        var status = (int)answer.StatusCode;
        var code = said?.Error is { } error && Known.Contains(error) ? error : HasSilentRefusals && status == 401 && said?.Message is null ? HostProblem.Gone : CodeOf(status);
        return new HostProblem(code, new PlaceAnswerException(status, said?.Message), place: name);
    }

    internal static string CodeOf(int status) => status switch
    {
        401 => HostProblem.SignIn,
        403 => HostProblem.Denied,
        404 or 410 => HostProblem.Gone,
        409 or 412 => HostProblem.Changed,
        415 or 422 => HostProblem.Unreadable,
        507 or 413 => HostProblem.Full,
        // 429: it is there and has no time.
        429 or 502 or 503 or 504 => HostProblem.Away,
        _ => HostProblem.Failed
    };

    private HostProblem Away(Exception? inner = null) => new(HostProblem.Away, inner, place: name);
    private HostProblem NoServer(Exception? inner = null) => new(HostProblem.Failed, inner ?? new PlaceAnswerException(200, "an answer without content"), place: name);

    public void Dispose() => _http.Dispose();

    /// <summary>Tells about every piece that is read.</summary>
    private sealed class Moving(Stream source, Action moved) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var count = await source.ReadAsync(buffer, cancellationToken);
            moved();
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/// <summary>What a server said, for the log; nothing of the request is in it.</summary>
public sealed class PlaceAnswerException(int status, string? message) : Exception($"The server answered {status}{(message is null ? "" : ": " + message)}")
{
    public int Status { get; } = status;
    /// <summary>In the words of the server; null when it gave no reason.</summary>
    public string? Said { get; } = message;
}
