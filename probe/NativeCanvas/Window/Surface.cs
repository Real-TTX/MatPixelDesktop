using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MatPixelDesktop.Browser;

namespace NativeCanvas.Window;

/// <summary>What a native surface around the page of today depends on: how fast the two talk, that menus lie above the browser, and where the keys go.</summary>
internal static class Surface
{
    private static readonly ConcurrentDictionary<string, TaskCompletionSource> Awaited = new();

    /// <param name="withHand">Uses the mouse and the keyboard of the system: only where nobody works (the CI).</param>
    public static async Task RunAsync(ProbeWindow window, bool withHand)
    {
        await window.ShowAsync(Side.Web);
        var web = window.Web!;
        web.Said += name => { if (Awaited.TryRemove(name, out var there)) there.TrySetResult(); };
        // 24 megapixels, 4 layers; the event "theme" carries what the experiment sends, the state what the page answers.
        Console.WriteLine("page: " + await web.AskAsync("""
            await (async () => {
              const app = window.matpixel, d = await import('/js/pixel/core/document.js');
              const colour = (r, g, b) => (r | g << 8 | b << 16 | 255 << 24) >>> 0;
              await app.create({ name: 'Messung', width: 6000, height: 4000, background: { r: 255, g: 255, b: 255 } });
              for (let i = 1; i < 4; i++) { app.commit(d.addLayer(app.doc, d.filledLayer(6000, 4000, colour(60 * i, 90, 200 - 40 * i), { name: 'Ebene ' + i })), { text: 'x', icon: 'plus' }); }
              app.setPanels(false);
              const say = (name) => fetch('/host/state', { method: 'POST', headers: { 'X-MatPixel': '1', 'Content-Type': 'application/json' }, body: JSON.stringify({ name, pictures: 1, unsaved: 0, busy: false, files: [] }) });
              window.MatUi.theme.set = (text) => {
                if (text[0] === 'p') { say(text); return; }
                if (text[0] !== 'o') { return; }
                app.preview(d.setLayer(app.doc, app.doc.active, { opacity: Number(text.split('v')[1]) / 100 }));
                requestAnimationFrame(() => say(text));
              };
              const r = document.querySelector('.mp-canvas').getBoundingClientRect();
              return `canvas ${Math.round(r.width)} x ${Math.round(r.height)} of ${innerWidth} x ${innerHeight} without the bars`;
            })()
            """, 30));

        async Task<double> TripAsync(string text)
        {
            var there = Awaited[text] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var start = Stopwatch.GetTimestamp();
            web.Editor.Theme = text;
            await there.Task.WaitAsync(TimeSpan.FromSeconds(3));
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        var trips = new List<double>();
        for (var i = 0; i < 300; i++) trips.Add(await TripAsync($"p{i}"));
        Say("there and back", trips.Skip(20));
        trips.Clear();
        // A slider that is being dragged: the next value goes when the page has drawn the one before.
        for (var i = 0; i < 200; i++) trips.Add(await TripAsync($"o{i}v{i % 100 + 1}"));
        Say("a value of a slider until the page has drawn it", trips.Skip(20));
        Console.WriteLine($"  that is {1000 / trips.Skip(20).Average():0} values a second");
        if (withHand && OperatingSystem.IsWindows()) await HandAsync(window, web);
    }

    private static void Say(string what, IEnumerable<double> numbers)
    {
        var all = numbers.Order().ToList();
        Console.WriteLine($"{what}: median {all[all.Count / 2]:0.0} ms, 95 % {all[(int)(all.Count * 0.95)]:0.0}, most {all[^1]:0.0} ({all.Count})");
    }

    // ---------------------------------------------------------------------------------------- the mouse and the keys

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint KeyFlags;
        [FieldOffset(20)] public uint MouseFlags;
    }

    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);

    private static async Task PressAsync(char key)
    {
        SendInput(2, [new Input { Type = 1, Key = key }, new Input { Type = 1, Key = key, KeyFlags = 2 }], 40);
        await Task.Delay(300);
    }

    private static async Task ClickAsync(Visual control, double x = 0.5, double y = 0.5)
    {
        var at = control.PointToScreen(new Point(control.Bounds.Width * x, control.Bounds.Height * y));
        SetCursorPos(at.X, at.Y);
        await Task.Delay(80);
        SendInput(1, [new Input { Type = 0, MouseFlags = 2 }], 40);
        await Task.Delay(40);
        SendInput(1, [new Input { Type = 0, MouseFlags = 4 }], 40);
        await Task.Delay(300);
    }

    private static async Task HandAsync(ProbeWindow window, WebPane web)
    {
        var own = 0;
        window.AddHandler(InputElement.KeyDownEvent, (_, _) => own++, RoutingStrategies.Tunnel, handledEventsToo: true);
        async Task TellAsync(string what) =>
            Console.WriteLine($"{what}: tool in the page {await web.AskAsync("window.matpixel.tool")}, page has the focus {await web.AskAsync("document.hasFocus()")}, keys the window saw {own}, control with the focus {window.FocusManager?.GetFocusedElement()?.GetType().Name ?? "none"}");

        SetForegroundWindow(window.TryGetPlatformHandle()!.Handle);
        await ClickAsync(web, 0.5, 0.4);
        await PressAsync('B');
        await TellAsync("click into the page, B");
        var buttons = window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).ToList();
        buttons[1].Focusable = false;
        await ClickAsync(buttons[1]);
        await PressAsync('E');
        await TellAsync("click on a native button that takes no focus, E");
        await ClickAsync(window.GetVisualDescendants().OfType<Slider>().First());
        await PressAsync('F');
        await TellAsync("click on a native slider, F");
        web.Browser!.TakeFocus();
        await Task.Delay(200);
        await PressAsync('G');
        await TellAsync("focus given back to the page, G");

        // A menu over the page: is it there, does a click into the page close it?
        var menu = new MenuFlyout { Placement = PlacementMode.RightEdgeAlignedTop };
        foreach (var text in new[] { "Bildgröße …", "Leinwandgröße …", "Nach rechts drehen", "Waagerecht spiegeln", "Alles zusammenfassen" }) menu.Items.Add(new MenuItem { Header = text });
        menu.ShowAt(window.GetVisualDescendants().OfType<Slider>().First());
        await Task.Delay(500);
        if (Environment.GetEnvironmentVariable("PROBE_SHOTS") is { } shots) Photo.SaveScreen(Path.Combine(shots, "menu.png"));
        var before = menu.IsOpen;
        await ClickAsync(web, 0.7, 0.8);
        Console.WriteLine($"menu over the page: open {before}, after a click into the page {menu.IsOpen}");
        menu.Hide();
    }
}
