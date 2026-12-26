using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using MatPixelDesktop;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Core.Infrastructure;
using SkiaSharp;
using static MatPixelDesktop.Browser.ObjectiveC;
using static Report;

// RealWindow <empty folder for the data and the pictures of the window> [--clipboard]
// With --clipboard, or in a CI, it also puts a picture on the clipboard: what somebody has copied is lost then.
var folder = Path.GetFullPath(args.Length > 0 ? args[0] : throw new ArgumentException("RealWindow <empty folder> [--clipboard]"));
var mayCopy = args.Contains("--clipboard") || Environment.GetEnvironmentVariable("CI") is not null;
Directory.CreateDirectory(folder);
Environment.SetEnvironmentVariable(AppPaths.DataVariable, Path.Combine(folder, "data"));
IBrowser? browser = null;
MainWindow? window = null;
var (closing, isClosed, knowsUs) = (new Stopwatch(), false, false);
var make = Browsers.Make;
Browsers.Make = options => browser = make(options);
using var limit = new Timer(_ => { Console.WriteLine("WRONG: it takes longer than 120 seconds"); Environment.Exit(3); }, null, TimeSpan.FromSeconds(120), Timeout.InfiniteTimeSpan);

if (OperatingSystem.IsWindows())
{
    var thread = new Thread(Start);
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
}
else Start();
// The program ends with its window, so the last checks are made behind it.
try
{
    Check(isClosed, "the window closes when the page has finished");
    Check((knowsUs || closing.Elapsed > TimeSpan.FromMilliseconds(600)) && closing.Elapsed < TimeSpan.FromSeconds(5), $"and waits for it, no longer ({closing.ElapsedMilliseconds} ms)");
}
catch (InvalidOperationException exception)
{
    Console.WriteLine("WRONG: " + exception.Message);
    return 1;
}
Console.WriteLine("ALL GOOD");
return 0;

void Start() => MatPixelDesktop.Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
{
    try { await WorkAsync(); }
    catch (Exception exception)
    {
        Console.WriteLine("WRONG: " + exception);
        Environment.Exit(1);
    }
}, DispatcherPriority.Background)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);

async Task WorkAsync()
{
    await Until(() => (window = ((IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Windows.OfType<MainWindow>().FirstOrDefault()) is { IsVisible: true }, "the window is there");
    await Task.Delay(500);
    Picture("1-start");

    await window!.ShowEditorAsync();
    await Until(async () => await AskAsync("document.querySelector('[data-ready=\"true\"]') ? 'ready' : 'waiting'") == "ready", "the editor is ready");
    Picture("2-editor");
    Check(await AskAsync("document.createElement('canvas').getContext('webgl2') ? 'yes' : 'no'") == "yes", "it has the graphics card (WebGL2)");
    Check(int.Parse(await AskAsync("(await (await fetch('/host/fonts', { headers: { 'X-MatPixel': '1' } })).json()).length")) > 5, "it reaches the program");
    // A kept database is the reason for the fixed address and the folder of the browser.
    Check(await AskAsync("await new Promise((go, no) => { const open = indexedDB.open('real-window', 1); open.onupgradeneeded = () => open.result.createObjectStore('kept'); open.onsuccess = () => { const put = open.result.transaction('kept', 'readwrite').objectStore('kept').put('yes', 'key'); put.onsuccess = () => go('kept'); }; open.onerror = no; })") == "kept", "it can keep pictures");
    if (mayCopy)
    {
        // Red and blue, 40 × 20, through the clipboard of the system and back.
        Check(await AskAsync("""
            await (async () => {
              const canvas = new OffscreenCanvas(40, 20), pen = canvas.getContext('2d');
              pen.fillStyle = '#f00'; pen.fillRect(0, 0, 20, 20); pen.fillStyle = '#00f'; pen.fillRect(20, 0, 20, 20);
              await fetch('/host/clipboard', { method: 'PUT', headers: { 'X-MatPixel': '1' }, body: await canvas.convertToBlob() });
              const back = await createImageBitmap(await (await fetch('/host/clipboard', { headers: { 'X-MatPixel': '1' } })).blob());
              pen.clearRect(0, 0, 40, 20); pen.drawImage(back, 0, 0);
              const at = (x) => [...pen.getImageData(x, 10, 1, 1).data].join('.');
              return [back.width, back.height, at(5), at(35)].join(' ');
            })()
            """) == "40 20 255.0.0.255 0.0.255.255", "a picture goes to the clipboard and back");
    }

    if (await AskAsync("window.matpixel?.host ? 'yes' : 'no'") == "yes")
    {
        var file = Path.Combine(folder, "Größe & Maß.png");
        await File.WriteAllBytesAsync(file, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg=="));
        // On a Mac the browser keeps what the last test has left open: its storage is not in the folder of the data.
        var before = int.Parse(await AskAsync("window.matpixel.pictures.length"));
        await window.OpenAsync([file]);
        await Until(async () => await AskAsync("window.matpixel.pictures.length") == $"{before + 1}", "a file of the program is open in the editor");
        var second = Path.Combine(folder, "zwei.png");
        File.Copy(file, second, overwrite: true);
        window.ShowPlace(MainWindow.Place.Start);
        await Task.Delay(1000);
        await window.OpenAsync([second]);
        await Until(async () => await AskAsync("window.matpixel.pictures.length") == $"{before + 2}", "and one more, from the start page");
        await Task.Delay(1000);
        Picture("2-open");
    }

    // The page crashes: a new one comes by itself, and what was kept is there.
    await AskAsync("window.isOld = 'old'");
    await CrashAsync();
    await Until(async () => await AskAsync("window.isOld ?? 'new'") == "new", "after a crash of the page there is a new one");
    Check(await AskAsync("await new Promise((go) => { const open = indexedDB.open('real-window', 1); open.onsuccess = () => { const get = open.result.transaction('kept').objectStore('kept').get('key'); get.onsuccess = () => go(get.result); }; })") == "yes", "what it has kept is still there");

    // The start page lies over it; the page still hears that MatPixel ends and may finish first.
    knowsUs = await AskAsync("window.matpixel?.host ? 'yes' : 'no'") == "yes";
    // An editor of before the host has nobody who listens: then the test does, and takes its time.
    if (!knowsUs) await AskAsync("(() => { const line = new EventSource('/host/events'); line.addEventListener('close', () => setTimeout(() => fetch('/host/closed', { method: 'POST', headers: { 'X-MatPixel': '1' } }), 700)); return 'listens'; })()");
    await Until(() => window.Core.Editor.IsListening, "the page listens");
    window.ShowPlace(MainWindow.Place.Start);
    await Task.Delay(1500);
    Picture("3-start-again");
    window.Closed += (_, _) =>
    {
        closing.Stop();
        isClosed = true;
    };
    closing.Start();
    window.Quit();
}

// Runs an expression in the page. It answers over the service, because WKWebView would need a block for it.
async Task<string> AskAsync(string expression)
{
    var id = Guid.NewGuid().ToString("N")[..8];
    await browser!.RunAsync($$"""
        (async () => {
          let answer; try { answer = String({{expression}}); } catch (error) { answer = 'error ' + error; }
          await fetch('/host/state', { method: 'POST', headers: { 'X-MatPixel': '1', 'Content-Type': 'application/json' }, body: JSON.stringify({ name: '{{id}} ' + answer, pictures: 1, unsaved: 0, busy: false, files: [] }) });
        })()
        """);
    for (var began = Stopwatch.StartNew(); began.Elapsed < TimeSpan.FromSeconds(3); await Task.Delay(30))
        if (window!.Core.Session.Name is { } name && name.StartsWith(id, StringComparison.Ordinal)) return name[9..];
    return "no answer";
}

async Task CrashAsync()
{
#if WINDOWS
    _ = ((WebView2Browser)browser!).CrashPageAsync();
    await Until(async () => await AskAsync("window.isOld ?? 'new'") == "new", "after a crash of the page there is a new one");
    await AskAsync("window.isOld = 'old'");
    // The process behind all pages.
    Process.GetProcessById((int)((WebView2Browser)browser!).BrowserProcess).Kill();
#else
    var process = ((WebKitBrowser)browser!).PageProcess;
    Check(process > 0, $"the page has a process of its own ({process})");
    Process.GetProcessById(process).Kill();
    await Task.CompletedTask;
#endif
}

void Picture(string name) => Shot.Take(window!, Path.Combine(folder, name + ".png"));

internal static class Report
{
    public static async Task Until(Func<Task<bool>> isSo, string what)
    {
        for (var began = Stopwatch.StartNew(); began.Elapsed < TimeSpan.FromSeconds(30); await Task.Delay(100))
        {
            if (!await isSo()) continue;
            Console.WriteLine("good: " + what);
            return;
        }
        throw new InvalidOperationException(what);
    }

    public static Task Until(Func<bool> isSo, string what) => Until(() => Task.FromResult(isSo()), what);

    public static void Check(bool isSo, string what)
    {
        if (!isSo) throw new InvalidOperationException(what);
        Console.WriteLine("good: " + what);
    }
}

/// <summary>A picture of the program's own window, with what the browser has drawn in it.</summary>
internal static partial class Shot
{
    public static void Take(Window window, string file)
    {
        var handle = window.TryGetPlatformHandle()!.Handle;
        if (OperatingSystem.IsMacOS()) TakeOnMac(handle, file);
        else if (OperatingSystem.IsWindows()) TakeOnWindows(handle, (int)(window.Bounds.Width * window.RenderScaling), (int)(window.Bounds.Height * window.RenderScaling), file);
    }

    private static void TakeOnMac(IntPtr window, string file)
    {
        var image = CGWindowListCreateImage(new Rectangle(double.PositiveInfinity, double.PositiveInfinity, 0, 0), 8, (uint)Send(window, Selector("windowNumber")), 1);
        if (image == IntPtr.Zero) return;
        var bitmap = Send(Send(Class("NSBitmapImageRep"), Selector("alloc")), Selector("initWithCGImage:"), image);
        if (Bytes(Representation(bitmap, Selector("representationUsingType:properties:"), 4, Send(Class("NSDictionary"), Selector("dictionary")))) is { } png) File.WriteAllBytes(file, png);
    }

    private static void TakeOnWindows(IntPtr window, int width, int height, string file)
    {
        const int RenderFullContent = 2, ClientOnly = 1;
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        var (screen, memory) = (GetDC(IntPtr.Zero), CreateCompatibleDC(IntPtr.Zero));
        var picture = CreateCompatibleBitmap(screen, width, height);
        var before = SelectObject(memory, picture);
        PrintWindow(window, memory, RenderFullContent | ClientOnly);
        SelectObject(memory, before);
        int[] head = [40, width, -height, 1 | 32 << 16, 0, 0, 0, 0, 0, 0];
        GetDIBits(memory, picture, 0, height, bitmap.GetPixels(), head, 0);
        DeleteObject(picture);
        DeleteDC(memory);
        ReleaseDC(IntPtr.Zero, screen);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(file, png.ToArray());
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr context);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool PrintWindow(IntPtr window, IntPtr context, uint flags);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr context);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr context, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr context, IntPtr thing);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(IntPtr thing);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(IntPtr context);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr context, IntPtr bitmap, int first, int count, IntPtr pixels, [In, Out] int[] head, uint usage);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern IntPtr Representation(IntPtr bitmap, IntPtr selector, nuint kind, IntPtr properties);
    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")] private static extern IntPtr CGWindowListCreateImage(Rectangle bounds, uint option, uint window, uint image);
}
