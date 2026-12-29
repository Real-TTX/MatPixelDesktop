using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MatDesktop;
using MatPixelDesktop;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Controls;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Dialogs;
using SkiaSharp;
using static MatPixelDesktop.Browser.ObjectiveC;
using static Report;

// RealWindow <empty folder for the data and the pictures of the window> [--clipboard]
// With --clipboard, or in a CI, it also puts a picture on the clipboard and works with keys and the mouse: what somebody has copied is lost then, and nobody may work at the computer.
var folder = Path.GetFullPath(args.Length > 0 ? args[0] : throw new ArgumentException("RealWindow <empty folder> [--clipboard]"));
var mayCopy = args.Contains("--clipboard") || Environment.GetEnvironmentVariable("CI") is not null;
Directory.CreateDirectory(folder);
Environment.SetEnvironmentVariable(AppPaths.DataVariable, Path.Combine(folder, "data"));
IBrowser? browser = null;
MainWindow? window = null;
var (closing, isClosed, isPretending) = (new Stopwatch(), false, false);
var make = Browsers.Make;
Browsers.Make = options => browser = make(options);
using var limit = new Timer(_ => { Console.WriteLine($"WRONG: it takes longer than {(OperatingSystem.IsLinux() ? 360 : 180)} seconds"); Environment.Exit(3); }, null, TimeSpan.FromSeconds(OperatingSystem.IsLinux() ? 360 : 180), Timeout.InfiniteTimeSpan);

if (OperatingSystem.IsWindows())
{
    var thread = new Thread(Start);
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
}
else
{
    if (OperatingSystem.IsLinux()) LinuxHand.UseClipboard();
    Start();
}
// The program ends with its window, so the last checks are made behind it.
try
{
    Check(isClosed, "the window closes when the page has finished");
    Check(closing.Elapsed < TimeSpan.FromSeconds(5), $"and does not wait for longer ({closing.ElapsedMilliseconds} ms)");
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
        if (OperatingSystem.IsLinux() && window is not null) LinuxHand.Tell(window, Path.Combine(folder, "9-wrong.png"));
        Environment.Exit(1);
    }
}, DispatcherPriority.Background)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);

async Task WorkAsync()
{
    await Until(() => (window = ((IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Windows.OfType<MainWindow>().FirstOrDefault()) is { IsVisible: true }, "the window is there");
    await Task.Delay(500);
    await PictureAsync("1-start");

    await window!.ShowEditorAsync();
#if !WINDOWS
    if (OperatingSystem.IsMacOS()) ((WebKitBrowser)browser!).CountAsSeen();
#endif
    await Until(async () => await AskAsync("document.querySelector('[data-ready=\"true\"]') ? 'ready' : 'waiting'") == "ready", "the editor is ready");
    await PictureAsync("2-editor");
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
    await PictureAsync("2-open");

    await HeadAsync();

    // The page crashes: a new one comes by itself, and what was kept is there.
    await AskAsync("window.isOld = 'old'");
    await CrashAsync();
    await Until(async () => await AskAsync("window.isOld ?? 'new'") == "new", "after a crash of the page there is a new one");
    // A new browser reads its storage first, which takes a moment on a slow computer.
    var kept = "";
    await Until(async () =>
    {
        var answer = await AskAsync("await new Promise((go) => { const open = indexedDB.open('real-window'); open.onerror = () => go(open.error); open.onsuccess = () => { if (!open.result.objectStoreNames.contains('kept')) { go('nothing'); return; } const get = open.result.transaction('kept').objectStore('kept').get('key'); get.onsuccess = () => go(get.result); }; })");
        if (answer != kept) Console.WriteLine("  kept: " + (kept = answer));
        return answer == "yes";
    }, "what it has kept is still there");
    await Until(async () => await AskAsync("window.matpixel?.pictures.length") == $"{before + 2}", "and the pictures that were open");

    // The start page lies over it; the page still hears that MatPixel ends and may finish first.
    await Until(() => window.Core.Editor.IsListening, "the page listens");
    await Until(() => Head().IsReady, "the head knows the new page");
    window.ShowPlace(MainWindow.Place.Start);
    await Task.Delay(1500);
    await PictureAsync("3-start-again");
    window.Closed += (_, _) =>
    {
        closing.Stop();
        isClosed = true;
    };
    closing.Start();
    window.Quit();
}

EditorHead Head() => window!.GetVisualDescendants().OfType<EditorHead>().Single();

// The menus and the keys: they are of the window, the picture is of the page.
async Task HeadAsync()
{
    var head = Head();
    await Until(() => head.IsReady && head.Menus is { Menus.Count: 8 }, "the window has the menus of the editor");
    if (!Hand.HasKeys)
    {
        Console.WriteLine("the screen is locked: the window only pretends to be the active one");
        isPretending = true;
        Hand.Pretend(window!);
        await Task.Delay(500);
    }
    Check(await AskAsync("document.querySelectorAll('.mp-head').length") == "0", "and the page none of its own");
    if (OperatingSystem.IsMacOS()) Check(Hand.MenuBar() is { Count: 9 } bar && bar.Skip(1).SequenceEqual(head.Menus!.Menus.Select(menu => menu.Text)), "they are in the menu bar of the system: " + string.Join(", ", Hand.MenuBar()));
    window!.Core.Editor.Run("addLayer");
    window.Core.Editor.Run("addLayer");
    await Until(async () => await Layers() == 3, "an entry works in the page");
    if (!mayCopy) return;
    window.Core.Editor.Run("paste");
    await Until(async () => await Layers() == 4, "and the one that pastes brings the picture on the clipboard");
    window.Core.Editor.Run("undo");
    await Until(async () => await Layers() == 3, "undo takes it back");

    // The keys belong to the page, also after a click on the title bar, and one press is one step.
    await AskAsync("matpixel.setTool('hand')");
    await Hand.KeyAsync("b");
    await Until(async () => await Tool() == "brush", "a key reaches the page");
    await Hand.KeyAsync("z", Hand.With.Main);
    await Task.Delay(400);
    Check(await Layers() == 2, $"undo by a key takes back one step ({await Layers()} layers)");
    await Hand.KeyAsync("v", Hand.With.Main);
    await Until(async () => await Layers() == 3, "the picture on the clipboard comes in by a key");
    await Task.Delay(400);
    Check(await Layers() == 3, "and only once");
    await Hand.KeyAsync("n", Hand.With.Main);
    await Until(async () => await Dialogs() == 1, "a browser would keep this key for itself");
    await Until(() => !head.IsReady, "the menus wait for the answer");
    await Hand.KeyAsync("escape");
    await Until(async () => await Dialogs() == 0, "the question is gone");
    await Until(() => head.IsReady, "the menus are back");

    // In a field the same keys mean the text, and none of them reaches the picture.
    // One of its own: on a small screen those of the editor are folded away.
    await AskAsync("(() => { const field = document.createElement('input'); field.id = 'field'; field.style.setProperty('position', 'fixed'); field.style.setProperty('left', '60px'); field.style.setProperty('top', '60px'); document.body.append(field); field.focus(); field.value = '37'; field.addEventListener('copy', () => { field.title += ' copy'; }); field.addEventListener('keydown', e => { field.title += ' ' + e.key + (e.ctrlKey ? '+ctrl' : ''); }); return 'there'; })()");
    if (OperatingSystem.IsLinux()) await Until(() => !LinuxHand.HasKeys(window), "after the question the page has the keys again");
    await Task.Delay(300);
    await Hand.KeyAsync("a", Hand.With.Main);
    await Hand.KeyAsync("c", Hand.With.Main);
    await Hand.KeyAsync("j", Hand.With.Main);
    await Task.Delay(400);
    Console.WriteLine($"  the field: {await AskAsync("document.hasFocus() + ' ' + document.activeElement.id + ' ' + document.activeElement.selectionStart + '-' + document.activeElement.selectionEnd + document.activeElement.title")}, the clipboard: {await window.Clipboard!.TryGetTextAsync() ?? "no text"}");
    await Until(async () => await TextOnClipboard() == "37", "in a field the keys select and copy its text");
    Check(await Layers() == 3, "and leaves the picture alone");
    if (OperatingSystem.IsLinux())
    {
        LinuxHand.Copy("from elsewhere");
        await Until(async () => await window.Clipboard!.TryGetTextAsync() == "from elsewhere", "the window reads what another program has copied");
    }
    await AskAsync("document.getElementById('field').remove()");
    await ToolsAsync();
    if (!OperatingSystem.IsMacOS()) await WindowsHeadAsync(head);
    await AskAsync("matpixel.setTool('hand')");
    await Hand.KeyAsync("b");
    await Until(async () => await Tool() == "brush", "in the end the page has the keys");
}

// The tools and their options are of the window, too. The mouse is the real one on Windows; on a Mac it goes into the own window.
async Task ToolsAsync()
{
    var (column, bar) = (window!.GetVisualDescendants().OfType<ToolColumn>().Single(), window!.GetVisualDescendants().OfType<OptionBar>().Single());
    await Until(() => bar.IsEnabled && column.IsEnabled, "the window has the tools of the editor");
    Check(await AskAsync("document.querySelectorAll('.mp-bar--tools, .mp-bar--options').length") == "0", "and the page none of its own");
    await AskAsync("matpixel.setTool('hand')");
    await Hand.ClickAsync(Button(column, "eraser"));
    await Until(async () => await Tool() == "eraser", "a click chooses a tool");
    await Hand.KeyAsync("b");
    await Until(async () => await Tool() == "brush", "after it the page has the keys");
    await Until(() => Find<ValueSlider>(bar).Count == 3, "the brush has its options");
    var slider = Find<ValueSlider>(bar)[0];
    var began = Stopwatch.StartNew();
    await Hand.DragAsync(slider, [.. Enumerable.Range(0, 12).Select(i => new Avalonia.Point(10 + i * 4, slider.Bounds.Height / 2))]);
    var size = Math.Round(1 + 999 * Math.Pow(slider.Value, 2.6));
    await Until(async () => await AskAsync("matpixel.tools.brush.size") == $"{size}", $"a slider gives the brush its size ({size} px, {began.ElapsedMilliseconds} ms)");
    await PictureAsync("2-tools");
    Screen("2-tools-screen");
    await Hand.KeyAsync("e");
    await Until(async () => await Tool() == "eraser", "and the page has the keys again");

    // A field of the window: the keys mean its text.
    await AskAsync("matpixel.setTool('select')");
    await Until(() => Find<NumberField>(bar).Any(one => one.IsEffectivelyVisible), "the selection has a number");
    var field = Find<NumberField>(bar).First(one => one.IsEffectivelyVisible);
    field.BringIntoView();
    await Task.Delay(100);
    await Hand.ClickAsync(field);
    await Until(() => field.IsFocused, "a click begins to write in it");
    await Hand.KeyAsync("a", Hand.With.Main);
    await Hand.KeyAsync("4");
    await Hand.KeyAsync("2");
    await Hand.KeyAsync("b");
    await Hand.KeyAsync("a", Hand.With.Main);
    await Hand.KeyAsync("c", Hand.With.Main);
    await Until(async () => (await window!.Clipboard!.TryGetTextAsync())?.StartsWith("42", StringComparison.Ordinal) == true, "its keys select and copy the text");
    Check(await AskAsync("matpixel.tool + ' ' + matpixel.tools.select.feather + ' ' + matpixel.doc.layers.length") == "select 42 3", "the value counts at once, and the picture hears none of the keys");
    await Hand.KeyAsync("enter");
    await Until(() => !field.IsFocused, "Enter ends it");
    await Hand.KeyAsync("b");
    await Until(async () => await Tool() == "brush", "and the page has the keys");

    // Whoever goes to the picture without Enter is done, too.
    await AskAsync("matpixel.setTool('select')");
    // A control that is not in the window says that it is visible, too.
    await Until(() => Find<NumberField>(bar).Any(one => one.IsEffectivelyVisible), "once more");
    field = Find<NumberField>(bar).First(one => one.IsEffectivelyVisible);
    field.BringIntoView();
    await Task.Delay(100);
    await Hand.ClickAsync(field);
    await Hand.KeyAsync("a", Hand.With.Main);
    await Hand.KeyAsync("2");
    await Hand.ClickAsync(browser!.Control, new Avalonia.Point(60, browser.Control.Bounds.Height - 60));
    await Until(async () => !bar.HasKeys && await AskAsync("matpixel.tools.select.feather") == "2", "a click into the picture ends it as well");
    await Hand.KeyAsync("e");
    await Until(async () => await Tool() == "eraser", "and the keys go there");

    window.Core.Editor.Run("addLayer");
    await Until(async () => await Layers() == 4, "a layer");
    await Hand.ClickAsync(bar.GetVisualDescendants().OfType<Button>().First(one => (one.Content as MatDesktop.MatIcon)?.Icon == "undo"));
    await Until(async () => await Layers() == 3, "the button takes it back");
    await Hand.ClickAsync(bar.GetVisualDescendants().OfType<Button>().First(one => (one.Content as MatDesktop.MatIcon)?.Icon == "plus"));
    await Until(async () => await AskAsync("matpixel.engine.view.z") != "1", "and one brings the picture closer");
    await SideAsync(bar);
    await FormsAsync();

    static Button Button(Visual part, string tag) => part.GetVisualDescendants().OfType<Button>().Single(one => one.Tag as string == tag);
    static List<T> Find<T>(Visual part) where T : Control => [.. part.GetVisualDescendants().OfType<T>()];
}

// Colour, layers and history.
async Task SideAsync(OptionBar bar)
{
    var side = window!.GetVisualDescendants().OfType<SideColumn>().Single();
    if (!side.IsVisible) await Hand.ClickAsync(bar.GetVisualDescendants().OfType<Button>().First(one => (one.Content as MatDesktop.MatIcon)?.Icon == "layers"));
    await Until(() => side.IsVisible && side.IsEnabled && side.Layers.Items.Count == 3, "the window has the layers of the picture");
    Check(await AskAsync("document.querySelectorAll('#mp-editor.is-sideless').length") == "1", "and the page no column of its own");
    await Until(() => Tiles().Count > 0 && Tiles().All(tile => tile.Item!.Picture is not null), "with small pictures of what is on them");
    var wheel = side.GetVisualDescendants().OfType<ColourWheel>().Single();
    await Hand.DragAsync(wheel, [.. Enumerable.Range(0, 8).Select(i => new Avalonia.Point(56 + i * 5, 56))]);
    await Until(async () => await AskAsync("'#' + ['r', 'g', 'b'].map((c) => matpixel.fore[c].toString(16).padStart(2, '0')).join('')") == wheel.Colour.ToHex(), $"the wheel gives a colour ({wheel.Colour.ToHex()})");
    await Hand.KeyAsync("b");
    await Until(async () => await Tool() == "brush", "after it the page has the keys");

    // The digits of a colour: the picture hears none of them.
    var hex = side.GetVisualDescendants().OfType<HexField>().Single();
    await Hand.ClickAsync(hex);
    await Until(() => hex.IsFocused, "a click begins to write the digits");
    await Hand.KeyAsync("a", Hand.With.Main);
    foreach (var digit in new[] { "e", "4", "0", "0", "2", "a" }) await Hand.KeyAsync(digit);
    await Hand.KeyAsync("enter");
    await Until(async () => await AskAsync("[matpixel.fore.r, matpixel.fore.g, matpixel.fore.b, matpixel.tool].join(' ')") == "228 0 42 brush", "they give a colour, too");

    var last = Tiles().OrderBy(tile => tile.TranslatePoint(default, side)!.Value.Y).Last();
    var id = last.Item!.Row.Id;
    await Hand.ClickAsync(last.NameText);
    await Until(async () => await AskAsync("matpixel.doc.active") == id, "a click chooses a layer");
    await Hand.KeyAsync("e");
    await Until(async () => await Tool() == "eraser", "and the page has the keys");
    var from = last.TranslatePoint(new Avalonia.Point(40, 24), side.Layers)!.Value;
    await Hand.DragAsync(side.Layers, [.. Enumerable.Range(0, 11).Select(i => new Avalonia.Point(from.X, from.Y + (4 - from.Y) * i / 10))]);
    await Until(async () => await AskAsync("matpixel.doc.layers.at(-1).id") == id, "one drags it to the top");
    await Until(() => side.Layers.Items[0].Row.Id == id, "and there it stands");
    await PictureAsync("2-side");
    await Hand.KeyAsync("z", Hand.With.Main);
    await Until(() => side.Layers.Items[^1].Row.Id == id, "undo by a key takes it back");

    var tabs = side.GetVisualDescendants().OfType<TabControl>().Single();
    await Hand.ClickAsync((Visual)((TabItem)tabs.Items[1]!).Header!);
    await Until(() => side.GetVisualDescendants().OfType<HistoryList>().Any(), "the other tab has the history");
    await Task.Delay(300);
    await PictureAsync("2-history");
    await Hand.KeyAsync("b");
    await Until(async () => await Tool() == "brush", "and the page still has the keys");
    await Hand.ClickAsync((Visual)((TabItem)tabs.Items[0]!).Header!);
    await Until(() => Tiles().Count == 3, "back to the layers");

    List<LayerTile> Tiles() => [.. side.GetVisualDescendants().OfType<LayerTile>().Where(tile => tile.IsEffectivelyVisible)];
}

// The values beside the picture, a question of the editor, and a pen on a Mac.
async Task FormsAsync()
{
    var side = window!.GetVisualDescendants().OfType<SideColumn>().Single();
    window.Core.Editor.Run("adjustCurves");
    await Until(() => side.Values.GetVisualDescendants().OfType<CurveField>().Any(one => one.IsEffectivelyVisible), "the curve of an adjustment stands in the column");
    var curve = side.Values.GetVisualDescendants().OfType<CurveField>().Single();
    await Task.Delay(300);
    await Hand.DragAsync(curve, [.. Enumerable.Range(0, 8).Select(i => new Avalonia.Point(curve.Bounds.Width * 0.5, curve.Bounds.Height * (0.5 - i * 0.03)))]);
    await Until(async () => await AskAsync("matpixel.layer.adjust.all.length") == "3", "the hand bends it");
    await PictureAsync("2-curve");
    await Hand.KeyAsync("z", Hand.With.Main);
    await Until(async () => await AskAsync("matpixel.layer.adjust?.all.length") == "2", "undo by a key works with a point of it, too");
    window.Core.Editor.Run("undo");
    await Until(async () => await Layers() == 3, "and takes the adjustment back");
    await Until(() => side.Values.Card is null, "the values are gone with it");

    window.Core.Editor.Run("imageSize");
    await Until(async () => await Dialogs() == 1, "a question of the editor is a window");
    var dialog = window.OwnedWindows.OfType<FormDialog>().Single();
    await Until(() => dialog.View.First?.IsFocused == true, "one can write at once");
    Screen("2-question");
    foreach (var digit in new[] { "4", "0", "0" }) await Hand.KeyAsync(digit);
    await Hand.KeyAsync("enter");
    await Until(async () => await Dialogs() == 0, "Enter answers it");
    await Until(async () => await AskAsync("!!matpixel.busy + ' ' + matpixel.doc.width + ' ' + matpixel.doc.height") == "false 400 400", "the picture is as large as somebody typed");
    await AskAsync("matpixel.setTool('hand')");
    await Hand.KeyAsync("b");
    await Until(async () => await Tool() == "brush", "and the page has the keys");
    if (OperatingSystem.IsMacOS()) await PenAsync();
    for (var steps = 0; steps < 6 && await AskAsync("matpixel.doc.width") == "400"; steps++)
    {
        window.Core.Editor.Run("undo");
        await Task.Delay(300);
    }
    await Until(async () => await AskAsync("matpixel.doc.width + ' ' + matpixel.doc.layers.length") == "2 3", "undo makes it small again");
}

// To WebKit a pen is a mouse: how hard it presses comes from the program.
async Task PenAsync()
{
    await AskAsync("matpixel.activate(matpixel.doc.layers.at(-1).id)");
    window!.Core.Editor.Run("addLayer");
    await Until(async () => await Layers() == 4, "a layer for the pen");
    await AskAsync("matpixel.setSetting('size', 60), matpixel.setSetting('hardness', 1), matpixel.setColour('fore', { r: 0, g: 0, b: 0 })");
    window.Core.Editor.Run("fit");
    await Task.Delay(500);
    var (from, to) = (await AtAsync(60, 200), await AtAsync(340, 200));
    await Hand.PenAsync(browser!.Control, from, to);
    await Until(async () => await AskAsync("!!matpixel.busy") == "false", "a line of the pen");
    var (thin, wide) = (await WidthAsync(90), await WidthAsync(310));
    await PictureAsync("2-pen");
    Check(thin > 0 && thin * 2 < wide, $"grows with its pressure ({thin} and {wide} pixels)");
    await Hand.PenAsync(browser.Control, from, to, isWiping: true);
    await Until(async () => await WidthAsync(310) < wide / 2, "and its other end wipes");
    Check(await Tool() == "brush" && await AskAsync("matpixel.pen") == "null", "then it is gone, and the tool is the same");

    async Task<Avalonia.Point> AtAsync(int x, int y)
    {
        var at = (await AskAsync($"(() => {{ const r = document.querySelector('.mp-canvas').getBoundingClientRect(), v = matpixel.engine.view, z = document.querySelector('.mp-canvas').width / r.width; return [r.left + (v.x + {x} * v.z) / z, r.top + (v.y + {y} * v.z) / z].join(' '); }})()")).Split(' ');
        return new Avalonia.Point(double.Parse(at[0], System.Globalization.CultureInfo.InvariantCulture), double.Parse(at[1], System.Globalization.CultureInfo.InvariantCulture));
    }

    async Task<int> WidthAsync(int x) => int.Parse(await AskAsync($"await (async () => {{ await matpixel.engine.prepare?.(matpixel.doc); let k = 0; for (let y = 0; y < 400; y++) {{ const p = matpixel.engine.pixel({x}, y); if (p[0] + p[1] + p[2] < 60 && p[3] > 200) {{ k++; }} }} return k; }})()"));
}

// What only a window of Windows and Linux has: menus that open above the page.
async Task WindowsHeadAsync(EditorHead head)
{
    var menu = head.GetVisualDescendants().OfType<Menu>().Single();
    var tops = menu.Items.OfType<MenuItem>().ToList();
    // The letters of Linux are wider: there the menus reach further to the right.
    await Hand.ClickAsync(head, OperatingSystem.IsLinux() ? tops[^1].TranslatePoint(new Avalonia.Point(tops[^1].Bounds.Width + 6, 4), head)!.Value : new Avalonia.Point(head.Bounds.Width * 0.45, 4));
    await AskAsync("matpixel.setTool('hand')");
    await Hand.KeyAsync("e");
    await Until(async () => await Tool() == "eraser", "after a click on the title bar the page still has the keys");
    await Hand.KeyAsync($"{tops[3].Tag}".ToLowerInvariant(), Hand.With.Alt);
    await Until(() => tops[3].IsSubMenuOpen, "Alt and a letter open a menu");
    await Task.Delay(300);
    Screen("2-menu");
    await Hand.KeyAsync("enter");
    await Until(async () => await Dialogs() == 1, "and Enter chooses its first entry");
    await Hand.KeyAsync("escape");
    await Until(async () => await Dialogs() == 0, "the page has the keys again");
    await Until(() => head.IsReady, "the menus are back");
    if (OperatingSystem.IsLinux())
    {
        await Until(() => !LinuxHand.HasKeys(window!), "and the page has the keys");
        await Task.Delay(300);
    }
    await Hand.KeyAsync("f10");
    await Until(() => tops[0].IsSubMenuOpen, "F10 opens the first one");
    await Hand.KeyAsync("escape");
    await Hand.KeyAsync("escape");
    await Until(() => !head.IsOpen, "Escape closes it");
    await Hand.ClickAsync(tops[1]);
    await Until(() => tops[1].IsSubMenuOpen, "a click opens a menu");
    await Hand.ClickAsync(browser!.Control, new Avalonia.Point(browser.Control.Bounds.Width * 0.6, browser.Control.Bounds.Height * 0.9));
    await Until(() => !head.IsOpen, "a click into the page closes it");
    // Behind the page nobody could choose anything.
    await Hand.ClickAsync(tops[3]);
    await Until(() => tops[3].IsSubMenuOpen, "the next one is open");
    await Task.Delay(300);
    await Hand.ClickAsync(tops[3].Items.OfType<MenuItem>().First(item => item.IsEnabled));
    await Until(async () => await Dialogs() == 1, "it lies above the page: a click chooses its entry");
    await Hand.KeyAsync("escape");
    await Until(async () => await Dialogs() == 0, "and the page has the keys again");
    await Until(() => head.IsReady, "the menus are back once more");
}

// On Linux as another program reads it, which is what counts there.
async Task<string?> TextOnClipboard() => OperatingSystem.IsLinux() ? LinuxHand.TextOnClipboard() : await window!.Clipboard!.TryGetTextAsync();
async Task<int> Layers() => int.TryParse(await AskAsync("matpixel.doc.layers.length"), out var count) ? count : -1;
async Task<string> Tool() => await AskAsync("matpixel.tool");
// The questions are windows. Behind a locked screen the one in front has to be told that it is.
async Task<int> Dialogs()
{
    if (await AskAsync("document.querySelectorAll('dialog').length") != "0") throw new InvalidOperationException("the page has a dialog of its own");
    var open = window!.OwnedWindows.OfType<FormDialog>().Where(dialog => dialog.IsActive || isPretending).ToList();
    if (isPretending) Hand.Pretend(open.LastOrDefault() as Window ?? window);
    return open.Count;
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
    // On Linux it is the one of our own children with this name (cut off by the kernel).
    var process = OperatingSystem.IsMacOS() ? ((WebKitBrowser)browser!).PageProcess : Process.GetProcessesByName("WebKitWebProcess").Where(one => File.ReadAllText($"/proc/{one.Id}/stat").Split(')')[^1].Split(' ')[2] == $"{Environment.ProcessId}").Select(one => one.Id).FirstOrDefault();
    Check(process > 0, $"the page has a process of its own ({process})");
    Process.GetProcessById(process).Kill();
    await Task.CompletedTask;
#endif
}

async Task PictureAsync(string name)
{
    // A new title (every answer of the page is one here) moves them for a moment.
    if (OperatingSystem.IsMacOS()) await Until(() => Math.Abs(Hand.TrafficLight(window!) - MatTitleBar.DefaultHeight / 2) <= 1, "the traffic lights are in the middle of the bar");
    Shot.Take(window!, Path.Combine(folder, name + ".png"));
}
void Screen(string name) => Shot.TakeScreen(window!, Path.Combine(folder, name + ".png"));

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
        else LinuxHand.Take(window, file);
    }

    /// <summary>The place of the window on the screen, with what lies above it: a menu is a window of its own.</summary>
    public static void TakeScreen(Window window, string file)
    {
        if (OperatingSystem.IsLinux()) LinuxHand.Take(window, file);
        if (!OperatingSystem.IsWindows()) return;
        var (width, height) = ((int)(window.Bounds.Width * window.RenderScaling), (int)(window.Bounds.Height * window.RenderScaling));
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        var (screen, memory) = (GetDC(IntPtr.Zero), CreateCompatibleDC(IntPtr.Zero));
        var picture = CreateCompatibleBitmap(screen, width, height);
        var before = SelectObject(memory, picture);
        BitBlt(memory, 0, 0, width, height, screen, window.Position.X, window.Position.Y, 0x40CC0020);
        SelectObject(memory, before);
        int[] head = [40, width, -height, 1 | 32 << 16, 0, 0, 0, 0, 0, 0];
        GetDIBits(memory, picture, 0, height, bitmap.GetPixels(), head, 0);
        DeleteObject(picture);
        DeleteDC(memory);
        ReleaseDC(IntPtr.Zero, screen);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(file, png.ToArray());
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
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int fromX, int fromY, uint how);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr context);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr context, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr context, IntPtr thing);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(IntPtr thing);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(IntPtr context);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr context, IntPtr bitmap, int first, int count, IntPtr pixels, [In, Out] int[] head, uint usage);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern IntPtr Representation(IntPtr bitmap, IntPtr selector, nuint kind, IntPtr properties);
    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")] private static extern IntPtr CGWindowListCreateImage(Rectangle bounds, uint option, uint window, uint image);
}
