using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MatDesktop;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Core.Models;
using SkiaSharp;
using Xunit;

// One after the other: the tests open ports and share the language of the program.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace MatPixelDesktop.Tests;

/// <summary>A MatPixel with folders of its own that go with it.</summary>
public sealed class TestApp : IAsyncDisposable
{
    private bool _isEnded;

    /// <param name="tokens">The keys of the connections, for the next start of the same MatPixel.</param>
    public TestApp(string? root = null, MatTokenStore? tokens = null)
    {
        Tokens = tokens ?? MatTokenStore.InMemory();
        Root = root ?? Directory.CreateTempSubdirectory("matpixel-test-").FullName;
        Directory.CreateDirectory(Folder("Bilder"));
        Core = new MatPixelApp(new AppPaths(Path.Combine(Root, "data")) { IsSeparate = true }, "test", Time, tokens: Tokens);
    }

    public string Root { get; }
    public Clock Time { get; } = new();
    public MatPixelApp Core { get; }
    public MatTokenStore Tokens { get; }
    public TestHost Host { get; } = new();
    public string Folder(string name) => Path.Combine(Root, name);
    /// <summary>A file in the folder of the pictures.</summary>
    public string File(string name) => Path.Combine(Root, "Bilder", name);

    public string Put(string name, byte[] content)
    {
        System.IO.File.WriteAllBytes(File(name), content);
        return File(name);
    }

    /// <summary>The service, and a page that has opened it.</summary>
    public async Task<TestPage> StartAsync()
    {
        await Core.StartEditorAsync(Host, TimeSpan.Zero);
        return await TestPage.EnterAsync(Core.Editor.Address);
    }

    /// <summary>The end of the program; the files stay for the next one.</summary>
    public async ValueTask EndAsync()
    {
        if (_isEnded) return;
        _isEnded = true;
        await Core.DisposeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await EndAsync();
        for (var attempt = 1; ; attempt++)
        {
            try { if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true); return; }
            catch (Exception exception) when (attempt < 20 && exception is IOException or UnauthorizedAccessException && attempt < 20) { await Task.Delay(100).ConfigureAwait(false); }
        }
    }
}

public sealed class Clock : TimeProvider
{
    public TimeSpan Ahead { get; set; }
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Ahead;
}

/// <summary>The window in a test: answers what the test has laid down and remembers what it was asked.</summary>
public sealed class TestHost : IEditorHost
{
    public List<string> Asked { get; } = [];
    public IReadOnlyList<string> ToOpen { get; set; } = [];
    public string? ToSave { get; set; }
    public byte[]? Clipboard { get; set; }
    public EditorState State { get; private set; } = new();

    public Task<IReadOnlyList<string>> PickToOpenAsync(bool isLayer) { Asked.Add($"open {isLayer}"); return Task.FromResult(ToOpen); }
    public Task<string?> PickToSaveAsync(string name, string type) { Asked.Add($"save {name} {type}"); return Task.FromResult(ToSave); }
    public Task<byte[]?> ReadClipboardAsync() => Task.FromResult(Clipboard);
    public Task WriteClipboardAsync(byte[] png) { Clipboard = png; return Task.CompletedTask; }
    public void Report(EditorState state) => State = state;
    public void Show(HostPage page) => Asked.Add($"show {page}");
    public HeadMenus? Menus { get; private set; }
    public HeadState? Head { get; private set; }
    public ToolSet? Tools { get; private set; }
    public ToolState? Tool { get; private set; }
    public Dictionary<string, byte[]> Small { get; } = [];
    public void Draw(HeadMenus menus) => Menus = menus;
    public void Draw(HeadState state) => Head = state;
    public void Draw(ToolSet tools) => Tools = tools;
    public void Draw(ToolState state) => Tool = state;
    public void Draw(string picture, byte[] png) => Small[picture] = png;
    public SideSet? Side { get; private set; }
    public LayerState? Layers { get; private set; }
    public HistoryState? History { get; private set; }
    public Palette? Palette { get; private set; }
    public void Draw(SideSet side) => Side = side;
    public void DrawLayers(LayerState? layers) => Layers = layers;
    public void Draw(HistoryState history) => History = history;
    public void Draw(Palette palette) => Palette = palette;
    public void DrawSmall(string name, byte[] png) => Small[name] = png;
    public (EditorForm? Card, FormState? Values, FormCounts? Counts, FormStack? Dialogs, FormAnswers? Answers) Forms { get; private set; }
    public void DrawCard(EditorForm? card) => Forms = Forms with { Card = card };
    public void DrawValues(FormState? values) => Forms = Forms with { Values = values };
    public void DrawCounts(FormCounts? counts) => Forms = Forms with { Counts = counts };
    public void Draw(FormStack dialogs) => Forms = Forms with { Dialogs = dialogs };
    public void Draw(FormAnswers answers) => Forms = Forms with { Answers = answers };
    /// <summary>What the dialogs with the places give.</summary>
    public IReadOnlyList<PictureFile> Browsed { get; set; } = [];
    public PictureFile? Placed { get; set; }
    public Task<IReadOnlyList<PictureFile>> BrowseAsync(bool isLayer, string? place) { Asked.Add($"browse {isLayer} {place}"); return Task.FromResult(Browsed); }
    public Task<PictureFile?> PickPlaceAsync(string name, bool isForLink, bool hasComputer) { Asked.Add($"place {name} {isForLink} {hasComputer}"); return Task.FromResult(Placed); }
    public Task ShareAsync(string file) { Asked.Add($"share {file}"); return Task.CompletedTask; }
    public void Visit(Uri page) => Asked.Add($"visit {page.AbsoluteUri}");
}

/// <summary>What the page of the editor does, without a browser.</summary>
public sealed class TestPage : IDisposable
{
    private readonly HttpClient _http = new(new SocketsHttpHandler { CookieContainer = new CookieContainer() });
    private readonly List<(string Name, JsonElement Data)> _events = [];
    private readonly CancellationTokenSource _ending = new();

    public Uri Address { get; private set; } = null!;
    public string Html { get; private set; } = "";
    public string Origin => Address.GetLeftPart(UriPartial.Authority);

    public static async Task<TestPage> EnterAsync(Uri address)
    {
        var page = new TestPage();
        using var answer = await page._http.GetAsync(address);
        answer.EnsureSuccessStatusCode();
        (page.Address, page.Html) = (answer.RequestMessage!.RequestUri!, await answer.Content.ReadAsStringAsync());
        return page;
    }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content = null, string? stamp = null, Action<HttpRequestMessage>? change = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(Address, path)) { Content = content };
        request.Headers.Add("X-MatPixel", "1");
        if (method != HttpMethod.Get) request.Headers.Add("Origin", Origin);
        if (stamp is not null) request.Headers.TryAddWithoutValidation("X-Stamp", stamp);
        change?.Invoke(request);
        return await _http.SendAsync(request);
    }

    public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(HttpMethod.Get, path);
    public Task<HttpResponseMessage> PostAsync(string path, object body) => PostTextAsync(path, JsonSerializer.Serialize(body));
    public Task<HttpResponseMessage> PostTextAsync(string path, string json) => SendAsync(HttpMethod.Post, path, new StringContent(json, Encoding.UTF8, "application/json"));
    public Task<HttpResponseMessage> PutAsync(string path, byte[] body, string? stamp = null) => SendAsync(HttpMethod.Put, path, new ByteArrayContent(body), stamp);

    public async Task<IReadOnlyList<PictureFile>> OpenAsync() => (await (await PostAsync("/host/open", new { asLayer = false })).Content.ReadFromJsonAsync<List<PictureFile>>())!;

    public static async Task<string> ErrorOf(HttpResponseMessage answer) => $"{(int)answer.StatusCode} {(await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()}";

    public async Task ListenAsync()
    {
        var stream = await _http.GetStreamAsync(new Uri(Address, "/host/events"), _ending.Token);
        _ = Task.Run(async () =>
        {
            using var reader = new StreamReader(stream);
            var name = "";
            try
            {
                while (await reader.ReadLineAsync(_ending.Token) is { } line)
                {
                    if (line.StartsWith("event: ", StringComparison.Ordinal)) name = line[7..];
                    else if (line.StartsWith("data: ", StringComparison.Ordinal)) lock (_events) _events.Add((name, JsonDocument.Parse(line[6..]).RootElement.Clone()));
                }
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException) { }
        });
    }

    public IReadOnlyList<(string Name, JsonElement Data)> Events { get { lock (_events) return [.. _events]; } }

    public async Task<JsonElement> EventAsync(string name, int count = 1)
    {
        for (var round = 0; round < 200; round++)
        {
            if (Events.Where(item => item.Name == name).Skip(count - 1).FirstOrDefault() is { Name: not null } found) return found.Data;
            await Task.Delay(50);
        }
        throw new TimeoutException($"No event {name}, only: {string.Join(", ", Events.Select(item => item.Name))}");
    }

    public void Dispose()
    {
        _ending.Cancel();
        _http.Dispose();
    }
}

public static class Sample
{
    /// <summary>A picture whose left half is red and whose right half is blue.</summary>
    public static byte[] Png(int width = 40, int height = 20, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        for (var x = 0; x < width; x++)
            for (var y = 0; y < height; y++) bitmap.SetPixel(x, y, x < width / 2 ? SKColors.Red : SKColors.Blue);
        using var written = bitmap.Encode(format, 100);
        return written.ToArray();
    }

    /// <summary>A photo from the checks of MatPixel: strand, kanu, mops.</summary>
    public static byte[] Photo(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "../../../../../external/MatPixel/tests/e2e/fixtures", name + ".jpg"));

    /// <summary>The middle of a photo.</summary>
    public static byte[] Detail(string name)
    {
        using var photo = Read(Photo(name));
        var side = Math.Min(photo.Width, photo.Height) * 2 / 3;
        using var detail = new SKBitmap(side, side);
        photo.ExtractSubset(detail, SKRectI.Create((photo.Width - side) / 2, (photo.Height - side) / 2, side, side));
        using var written = detail.Encode(SKEncodedImageFormat.Jpeg, 90);
        return written.ToArray();
    }

    /// <summary>The small picture the editor makes of a photo with a text on a layer.</summary>
    public static byte[] Preview(string name, string text)
    {
        using var photo = Read(Photo(name));
        using var small = photo.Resize(new SKImageInfo(320, 320 * photo.Height / photo.Width), SKFilterQuality.High);
        using (var canvas = new SKCanvas(small))
        using (var paint = new SKPaint { Color = SKColors.White, TextSize = 44, IsAntialias = true, FakeBoldText = true, TextAlign = SKTextAlign.Center })
            canvas.DrawText(text, small.Width / 2f, small.Height * 0.36f, paint);
        using var written = small.Encode(SKEncodedImageFormat.Png, 100);
        return written.ToArray();
    }

    public static SKBitmap Read(byte[] picture) => SKBitmap.Decode(picture) ?? throw new InvalidDataException("no picture");
}
