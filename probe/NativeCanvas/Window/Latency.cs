using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using NativeCanvas.Core;

namespace NativeCanvas.Window;

/// <summary>
/// From the hand to the screen: a movement goes to the window, and a pixel of the screen is watched until the brush is there.
/// The same movements go to the native canvas and to the page in WebView2.
/// </summary>
internal static class Latency
{
    private const int Step = 60, Radius = 40, PerRow = 8, Rows = 6;

    private delegate bool EachWindow(nint window, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint parent, EachWindow each, nint parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, [Out] char[] name, int size);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint milliseconds);

    public sealed record Result(string Side, string Eye, int Missed, List<double> Touch, List<double> Follow)
    {
        public static string Stats(List<double> times)
        {
            if (times.Count == 0) return "nothing was seen";
            var sorted = times.Order().ToList();
            return $"median {sorted[sorted.Count / 2]:0.0} ms, 95 % {sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * 0.95))]:0.0}, least {sorted[0]:0.0}, most {sorted[^1]:0.0} ({sorted.Count})";
        }

        public override string ToString() => $"{Side} ({Eye}): follow {Stats(Follow)}; first touch {Stats(Touch)}; missed {Missed}";
    }

    public static async Task<Result> RunAsync(ProbeWindow window, Side side, bool isPen)
    {
        var (handle, left, top) = await PrepareAsync(window, side);
        var name = $"{side.ToString().ToLowerInvariant()}-{(isPen ? "pen" : "mouse")}";
        var result = await Task.Run(() =>
        {
            using var hand = Take(handle, isPen, side == Side.Web);
            using IEye eye = OperatingSystem.IsWindows() ? new ScreenEye(left, top) : OperatingSystem.IsMacOS() ? new MacEye(handle) : throw new PlatformNotSupportedException();
            return Watch(name, hand, eye, left, top);
        });
        await EndAsync(window, name);
        return side == Side.Web ? result : result with { Eye = $"{result.Eye}, last frame {window.Easel.FrameMs:0.0} ms" };
    }

    private static Hand Take(nint handle, bool isPen, bool isPage) => OperatingSystem.IsMacOS() ? new MacHand(handle, isPen, isPage) : OperatingSystem.IsWindows() ? isPen ? new Hand.Pen() : new Hand.Mouse(handle) : throw new PlatformNotSupportedException();

    /// <summary>One stroke with a pressure that grows, and what arrived of it: the kind of pointer, the pressures and the tilt.</summary>
    public static async Task<string> PressureAsync(ProbeWindow window, Side side, bool isFast)
    {
        var (handle, left, top) = await PrepareAsync(window, side);
        var heard = new List<string>();
        void Hear() => heard.Add($"{window.Easel.Pointer} {window.Easel.Pressure:0.00} {window.Easel.Tilt.X:0}/{window.Easel.Tilt.Y:0} x{window.Easel.PointsPerEvent}");
        if (side == Side.Web)
            await window.Web!.AskAsync("(window.heard = [], document.addEventListener('pointermove', (e) => window.heard.push(`${e.pointerType} ${e.pressure.toFixed(2)} ${e.tiltX}/${e.tiltY} x${e.getCoalescedEvents ? Math.max(1, e.getCoalescedEvents().length) : 1}`), true), 'ok')");
        else window.Easel.Heard += Hear;
        await Task.Run(() =>
        {
            using var hand = Take(handle, true, side == Side.Web);
            if (OperatingSystem.IsWindows()) _ = timeBeginPeriod(1);
            hand.Hover(left, top + 200);
            hand.Down(left, top + 200, 0.05);
            // About 240 points a second, as a good pen sends them, or four times as many.
            for (var i = 1; i <= 240; i++)
            {
                hand.Move(left + i * 2, top + 200 + (int)(60 * Math.Sin(i / 30.0)), 0.05 + 0.95 * i / 240);
                if (!isFast || i % 4 == 0) Thread.Sleep(4);
            }
            hand.Up(left + 480, top + 200);
        });
        await Task.Delay(500);
        if (side != Side.Web) window.Easel.Heard -= Hear;
        var list = side == Side.Web ? (await window.Web!.AskAsync("(window.heard.some((l) => !l.includes(' 0.00 ')) ? window.heard.filter((l) => !l.includes(' 0.00 ')) : window.heard).join(', ') || 'nothing x0'")).Split(", ") : heard.Where(l => !l.Contains(" 0.00 ") && !l.Contains(" 0,00 ")).ToArray();
        var name = $"{side.ToString().ToLowerInvariant()}-{(isFast ? "fast" : "pressure")}";
        await EndAsync(window, name);
        var points = list.Sum(l => int.Parse(l[(l.LastIndexOf((char)120) + 1)..], System.Globalization.CultureInfo.InvariantCulture));
        return $"{name}: {points} of 240 points in {list.Length} events, first {list.FirstOrDefault()}, middle {list.ElementAtOrDefault(list.Length / 2)}, last {list.LastOrDefault()}";
    }

    private static async Task<(nint Handle, int Left, int Top)> PrepareAsync(ProbeWindow window, Side side)
    {
        // As much of the window as the screen has room for.
        var room = window.Screens.Primary!.WorkingArea;
        window.Position = room.Position;
        (window.Width, window.Height) = (Math.Min(1200, room.Width / window.RenderScaling), Math.Min(780, (room.Height - 40) / window.RenderScaling));
        window.Topmost = true;
        if (OperatingSystem.IsMacOS()) window.Activate();
        await window.ShowAsync(side);
        const int width = 6000, height = 4000;
        if (side == Side.Web) await PaperAsync(window.Web!, width, height);
        else
        {
            window.Use(new Brush(Radius * 2) { Colour = (0, 0, 0) });
            await Task.Delay(500);
            window.Easel.Show(Document.Paper(width, height, 4), new View(1, -2000, -1500));
        }
        await Task.Delay(1200);
        var stage = window.View;
        var corner = stage.PointToScreen(new Point(0, 0));
        var size = new PixelSize((int)(stage.Bounds.Width * window.RenderScaling), (int)(stage.Bounds.Height * window.RenderScaling));
        var handle = window.TryGetPlatformHandle()!.Handle;
        // The middle of the stage: there is paper on both sides of the switch.
        if (OperatingSystem.IsWindows())
        {
            if (side == Side.Web) handle = PageOf(handle);
            if (stage is DirectView direct) handle = direct.Handle;
        }
        return (handle, corner.X + size.Width / 2 - Step * PerRow / 2, corner.Y + size.Height / 2 - 40 * Rows);
    }

    private static async Task EndAsync(ProbeWindow window, string name)
    {
        await Task.Delay(200);
        if (Environment.GetEnvironmentVariable("PROBE_SHOTS") is { } shots) Photo.Save(window.TryGetPlatformHandle()!.Handle, Path.Combine(shots, name + ".png"));
        window.Topmost = false;
    }

    private static async Task PaperAsync(WebPane web, int width, int height)
    {
        await web.Browser!.RunAsync($$"""
            (async () => {
              window.probeReady = false;
              const [d, { Snapshot }, { tileRect, allTiles }] = await Promise.all(['document', 'snapshot', 'tiles'].map((n) => import(`/js/pixel/core/${n}.js`))), app = window.matpixel;
              const paper = new Map(allTiles({{width}}, {{height}}).map((key) => { const r = tileRect(key, {{width}}, {{height}}); return [key, Snapshot.from(r.w, r.h, new Uint8Array(r.w * r.h * 4).fill(255))]; }));
              const layers = [d.makeLayer({ name: 'Papier', tiles: paper }), ...[2, 3, 4].map((n) => d.makeLayer({ name: `Ebene ${n}` }))];
              await app.add({ ...d.makeDocument({{width}}, {{height}}, layers), active: layers[2].id }, 'Messung', { text: 'Messung', icon: 'file-new' });
              Object.assign(app.settings, { size: {{Radius * 2}}, hardness: 1, opacity: 1 });
              app.fore = { r: 0, g: 0, b: 0, a: 1 };
              app.setView({ z: 1, x: -2000, y: -1500 });
              window.probeReady = true;
            })()
            """);
        for (var i = 0; i < 100; i++)
        {
            if (await web.AskAsync("window.probeReady === true && window.matpixel.tool") == "brush") return;
            await Task.Delay(200);
        }
        throw new InvalidOperationException("The page did not get its picture");
    }

    /// <summary>The window of Chromium that takes the mouse.</summary>
    private static nint PageOf(nint window)
    {
        nint found = 0;
        EnumChildWindows(window, (child, _) =>
        {
            var name = new char[80];
            var length = GetClassNameW(child, name, name.Length);
            if (new string(name, 0, length) == "Chrome_RenderWidgetHostHWND") found = child;
            return found == 0;
        }, 0);
        return found != 0 ? found : throw new InvalidOperationException("The page has no window");
    }

    private static Result Watch(string side, Hand hand, IEye eye, int left, int top)
    {
        if (OperatingSystem.IsWindows()) _ = timeBeginPeriod(1);
        var random = new Random(7);
        var (touch, follow, missed) = (new List<double>(), new List<double>(), 0);
        var dirty = 0;
        bool IsWhite(int x, int y)
        {
            for (var i = 0; i < 40; i++, Thread.Sleep(5)) if (eye.Next(x, y, 50) is { } now && (now.Colour & 0xFF) > 200) return true;
            return false;
        }
        void Sample(Action act, int x, int y, List<double> times)
        {
            Thread.Sleep(random.Next(40, 90));
            // What waited is old. Without the word of the system the place has to be white before, else nothing can be measured there.
            while (eye.IsExact && eye.Next(x, y, 0) is not null) { }
            if (!eye.IsExact && eye.Problem is null && !IsWhite(x, y)) { dirty++; act(); return; }
            var start = Stopwatch.GetTimestamp();
            act();
            while (Stopwatch.GetElapsedTime(start) < TimeSpan.FromMilliseconds(eye.Problem is null ? 400 : 30))
                if (eye.Next(x, y, 50) is { } seen && (seen.Colour & 0xFF) < 100 && seen.Ticks >= start && (eye.IsExact || eye.Next(x, y, 50) is { } again && (again.Colour & 0xFF) < 100))
                {
                    times.Add(Stopwatch.GetElapsedTime(start, seen.Ticks).TotalMilliseconds);
                    return;
                }
            missed++;
        }
        for (var row = 0; row < Rows; row++)
        {
            var y = top + row * (Radius * 2 + 6);
            hand.Hover(left, y);
            Sample(() => hand.Down(left, y), left, y, touch);
            for (var i = 1; i <= PerRow; i++)
            {
                var x = left + i * Step;
                Sample(() => hand.Move(x, y), x, y, follow);
            }
            hand.Up(left + PerRow * Step, y);
        }
        return new Result(side, (eye.Problem is { } problem ? $"{eye.Name}, {problem}" : eye.Name) + (dirty > 0 ? $", {dirty} places were not white" : ""), missed, touch, follow);
    }
}
