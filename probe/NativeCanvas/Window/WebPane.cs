using Avalonia.Controls;
using MatPixelDesktop;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Core.Models;

namespace NativeCanvas.Window;

/// <summary>The editor as MatPixel Desktop shows it today, to compare with: the same page in the same browser, with its own data and port.</summary>
internal sealed class WebPane : Panel, IEditorHost
{
    private readonly MatPixelApp _core;
    private readonly string _folder;

    public WebPane(string folder)
    {
        _folder = folder;
        Directory.CreateDirectory(folder);
        _core = new MatPixelApp(new AppPaths(folder) { IsSeparate = true }, "probe");
    }

    public IBrowser? Browser { get; private set; }

    public async Task StartAsync()
    {
        await _core.StartEditorAsync(this);
        Browser = Browsers.Make(new BrowserOptions(Path.Combine(_folder, "browser"), IsSeparate: true, IsDeveloper: true));
        Children.Add(Browser.Control);
        await Browser.StartAsync();
        // A locked screen counts as a window nobody sees: then the page would hardly work.
        if (Browser is WebKitBrowser page) page.CountAsSeen();
        Browser.Navigate(_core.Editor.Address);
        while (await AskAsync("document.querySelector('#mp-editor[data-ready]') ? 'ready' : 'waiting'") != "ready") await Task.Delay(100);
    }

    /// <summary>Runs an expression in the page; the answer comes back over the service, because WKWebView would need a block for it.</summary>
    public async Task<string> AskAsync(string expression, int seconds = 3)
    {
        var id = Guid.NewGuid().ToString("N")[..8];
        await Browser!.RunAsync($$"""
            (async () => {
              let answer; try { answer = String({{expression}}); } catch (error) { answer = 'error ' + error; }
              await fetch('/host/state', { method: 'POST', headers: { 'X-MatPixel': '1', 'Content-Type': 'application/json' }, body: JSON.stringify({ name: '{{id}} ' + answer, pictures: 1, unsaved: 0, busy: false, files: [] }) });
            })()
            """);
        for (var end = DateTime.UtcNow.AddSeconds(seconds); DateTime.UtcNow < end; await Task.Delay(20))
            if (_state?.Name is { } name && name.StartsWith(id, StringComparison.Ordinal)) return name[9..];
        return "no answer";
    }

    /// <summary>The pictures to compare, drawn by this page.</summary>
    public async Task PixelsAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        using var file = new StreamReader(typeof(WebPane).Assembly.GetManifestResourceStream("pixels-page.js")!);
        await Browser!.RunAsync($$"""
            (() => {
              {{await file.ReadToEndAsync()}}
              window.made = null;
              pictures().then((all) => { window.made = all; }, (error) => { window.made = { error: String(error) }; });
            })()
            """);
        while (await AskAsync("window.made ? 1 : 0", 60) != "1") await Task.Delay(300);
        foreach (var name in (await AskAsync("Object.keys(window.made).join()")).Split((char)44))
        {
            var text = await AskAsync($"window.made[\"{name}\"]", 30);
            if (name is "card" or "error") Console.WriteLine($"{name}: {text}");
            else await File.WriteAllBytesAsync(Path.Combine(folder, name + ".rgba"), Convert.FromBase64String(text));
        }
    }

    /// <summary>The measurement of the web editor, run in this page.</summary>
    public async Task<string> SpeedAsync(int layers, int frames = 60)
    {
        using var file = new StreamReader(typeof(WebPane).Assembly.GetManifestResourceStream("speed-page.js")!);
        await Browser!.RunAsync($$"""
            (() => {
              {{await file.ReadToEndAsync()}}
              window.speed = null;
              measure({ layers: {{layers}}, frames: {{frames}} }).then((made) => { window.speed = made; }, (error) => { window.speed = { error: String(error) }; });
            })()
            """);
        while (await AskAsync("window.speed ? 1 : 0", 60) != "1") await Task.Delay(500);
        var lines = new List<string>();
        for (var i = 0; await AskAsync($"Object.keys(window.speed)[{i}]") is not "undefined" and var name; i++)
            lines.Add($"  {name}: {await AskAsync($"JSON.stringify(Object.values(window.speed)[{i}])")}");
        return string.Join("\n", lines);
    }

    private EditorState? _state;

    /// <summary>The page has sent a state with this name.</summary>
    public event Action<string>? Said;

    public EditorService Editor => _core.Editor;

    public void Report(EditorState state)
    {
        _state = state;
        Said?.Invoke(state.Name);
    }

    public Task<IReadOnlyList<string>> PickToOpenAsync(bool isLayer) => Task.FromResult<IReadOnlyList<string>>([]);
    public Task<string?> PickToSaveAsync(string name, string type) => Task.FromResult<string?>(null);
    public Task<byte[]?> ReadClipboardAsync() => Task.FromResult<byte[]?>(null);
    public Task WriteClipboardAsync(byte[] png) => Task.CompletedTask;
    public void Show(HostPage page) { }
    public void Visit(Uri page) { }
}
