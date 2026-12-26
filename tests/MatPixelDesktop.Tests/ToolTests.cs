using System.Net;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MatDesktop;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Controls;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Models;
using Xunit;
using static MatPixelDesktop.Tests.WindowTests;

namespace MatPixelDesktop.Tests;

/// <summary>The tools of the editor: what the page says of them, what the window draws, and what goes back.</summary>
public sealed class ToolTests
{
    /// <summary>The tools as the editor sends them (fixtures, taken from the real one).</summary>
    private static string Tools(string language) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", $"tools-{language}.json"));

    private static string Menus(string language) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", $"menus-{language}.json"));

    private static object State(int n, string id, object values, string[]? hidden = null, string[]? on = null, object[]? panels = null, string zoom = "100 %", string fore = "#e4572e", bool bare = false) => new
    {
        n, id, values, hidden = hidden ?? [], on = on ?? [], zoom, bare, panels = panels ?? [],
        colours = new[] { new { id = "fore", text = "Vordergrundfarbe", colour = fore, on = true }, new { id = "back", text = "Hintergrundfarbe", colour = "#ffffff", on = false } }
    };

    private static object Head(string? typing = null, params string[] off) => new { off, on = Array.Empty<string>(), marks = Array.Empty<string>(), pictures = new[] { new { id = "a", name = "Strand", unsaved = false } }, active = "a", main = new { id = "export", text = "Exportieren", hint = "" }, saving = "saved", text = "", typing };

    // The same table stands in tests/js/scale.test.js of MatPixel.
    [Fact]
    public void A_slider_means_the_same_here_and_in_the_page()
    {
        var size = new ToolOption("slider", "Größe", "size", 1, 1000, 1, "px", Power: 2.6);
        var opacity = new ToolOption("slider", "Deckkraft", "opacity", 0.01, 1, 0.01, "%", 100);
        Assert.Equal([1, 28, 166, 474, 1000], new[] { 0, 0.25, 0.5, 0.75, 1 }.Select(size.ValueAt));
        Assert.Equal([0.01, 0.29, 0.51, 1, 1, 0.01], new[] { 0, 0.284, 0.5, 1, 2, -1 }.Select(opacity.ValueAt));
        for (var place = 0.0; place <= 1; place += 0.05) Assert.Equal(size.ValueAt(place), size.ValueAt(size.PlaceOf(size.ValueAt(place))));
        Assert.Equal(["24 px", "80 %", "9 %"], [size.Write(24), opacity.Write(0.8), new ToolOption("slider", "", "t", 0, 255, 1, "%", 100 / 255.0).Write(24)]);
        Assert.False(new ToolOption("slider", "", "t").IsWhole);
        Assert.Equal((1.2, 1.2, null), (NumberField.Parse("1,2"), NumberField.Parse(" 1.2 "), NumberField.Parse("1,2x")));
    }

    [Fact]
    public void Only_one_value_is_on_its_way_and_the_end_always_arrives()
    {
        var (clock, sent, isThere) = (new Watch(), new List<string>(), true);
        var orders = new ToolOrders((name, data) =>
        {
            if (isThere) sent.Add(name + JsonSerializer.Serialize(data));
            return isThere;
        }, clock);
        foreach (var size in new[] { 10, 11, 12, 13 }) orders.Set("brush", "size", size, isMoving: true);
        Assert.Equal(["""set{"tool":"brush","key":"size","value":10,"live":true,"n":1}"""], sent);
        // A state from before does not count; the answer sends the last of what has come since.
        Assert.False(orders.Take(At(0)));
        Assert.False(orders.Take(At(1)));
        Assert.Equal("""set{"tool":"brush","key":"size","value":13,"live":true,"n":2}""", sent[^1]);
        orders.Set("brush", "size", 14, isMoving: true);
        orders.Set("brush", "size", 15);
        Assert.Equal("""set{"tool":"brush","key":"size","value":15,"live":false,"n":3}""", sent[^1]);
        Assert.Equal(3, sent.Count);
        Assert.False(orders.Take(At(2)));
        Assert.True(orders.Take(At(3)));
        Assert.Equal(3, sent.Count);
        // One that never answers is not waited for, and an order nobody has heard is none.
        orders.Choose("hand");
        clock.Ahead += ToolOrders.Patience;
        Assert.True(orders.Take(At(3)));
        isThere = false;
        orders.Choose("brush");
        Assert.True(orders.Take(At(3)));
        isThere = true;
        orders.Forget();
        orders.ShowPanel("layers");
        orders.Press("clone", "source");
        orders.ShowColour("back");
        Assert.Equal(["""panel{"id":"layers","n":1}""", """set{"tool":"clone","key":"source","n":2}""", """colour{"id":"back","n":3}"""], sent[^3..]);

        static ToolState At(int n) => new(n, "brush", new Dictionary<string, JsonElement>(), [], [], "", [], [], false);
    }

    [Theory]
    [InlineData("de"), InlineData("en")]
    public async Task The_window_draws_the_tools_and_their_options(string language)
    {
        await using var app = new TestApp();
        await InWindowAsync(async () =>
        {
            App.UseLanguage(language);
            App.UseTheme("light");
            string Say(string german, string english) => language == "de" ? german : english;
            FakeBrowser.Last = null;
            Browsers.Make = options => new FakeBrowser(options);
            using var updater = new Updater(app.Core);
            var window = new MainWindow(app.Core, updater);
            window.Show();
            var (column, bar) = (window.GetVisualDescendants().OfType<ToolColumn>().Single(), window.GetVisualDescendants().OfType<OptionBar>().Single());
            Assert.False(column.IsVisible || bar.IsVisible);
            await window.NewAsync();
            await Until(() => FakeBrowser.Last?.Page is not null);
            var (browser, page) = (FakeBrowser.Last!, FakeBrowser.Last!.Page!);
            // Their place is there before the page speaks.
            Assert.True(column.IsVisible && bar.IsVisible && !column.IsEnabled && !bar.IsEnabled);
            await page.PostTextAsync("/host/native/menus", Menus(language));
            await page.PostTextAsync("/host/native/tools", Tools(language));
            await page.PostAsync("/host/native/tool", State(0, "brush", new { size = 24, hardness = 0.8, opacity = 1 }));
            await page.PostAsync("/host/native/head", Head(null, "redo"));
            await browser.SayAsync(Say("Strand", "Beach"), 1);
            await Until(() => bar.IsEnabled && ToolsOf(column).Count == 12);
            Assert.All(Icons(window), icon => Assert.True(icon.IsResolved, icon.Icon));
            Assert.Equal((Say("Pinsel (B)", "Brush (B)"), "brush"), (AutomationProperties.GetName(Active(column)), Active(column).Tag));
            Assert.Equal(["24 px", "80 %", "100 %"], Texts(bar).Where(text => text.Contains(" px") || text.Contains(" %")).Take(3));
            Assert.Equal([true, false], new[] { "undo", "redo" }.Select(id => Command(bar, language, id).IsEnabled));
            await Shot(window, language, "20-tools-brush");

            // Every tool has room for all of its options in a window as it is the first time.
            var values = new { size = 1000, hardness = 1, opacity = 1, tolerance = 255, feather = 100, form = "rect", op = "add", connected = true, all = true, aligned = true, ratio = "keep", to = "none", font = "Inter", bold = true, italic = true, align = "left", line = 1.25, fill = true, stroke = true, width = 300, radius = 1000, points = 20 };
            foreach (var tool in ToolsOf(column).Select(button => (string)button.Tag!))
            {
                await page.PostAsync("/host/native/tool", State(0, tool, values));
                await Until(() => Active(column).Tag as string == tool);
                await Task.Delay(40);
                var scroll = Find<ScrollViewer>(bar).First();
                Assert.True(scroll.Extent.Width <= scroll.Viewport.Width, $"{tool}: {scroll.Extent.Width} of {scroll.Viewport.Width}");
            }

            // A tool: chosen at once, and a state from before does not take it back.
            Press(ToolsOf(column).Single(tool => tool.Tag as string == "text"));
            var chosen = await page.EventAsync("tool");
            Assert.Equal(("text", 1), (chosen.GetProperty("id").GetString(), chosen.GetProperty("n").GetInt32()));
            await page.PostAsync("/host/native/tool", State(0, "brush", new { size = 24, hardness = 0.8, opacity = 1 }, zoom: "50 %"));
            await Task.Delay(80);
            Assert.Equal("text", Active(column).Tag);
            object Text(object? size = null, string font = "Lora") => new { font, size = size ?? 72, bold = true, italic = false, align = "center", line = 1.2 };
            await page.PostAsync("/host/native/tool", State(1, "text", Text(), zoom: "50 %"));
            await Until(() => Find<NumberField>(bar).Count == 2);
            Assert.Equal(["72", Say("1,2", "1.2")], Find<NumberField>(bar).Select(field => field.Text));
            Assert.Equal([true, false, false, true, false], Find<ToggleButton>(bar).Select(toggle => toggle.IsChecked == true));
            await Shot(window, language, "21-tools-text");

            // A number counts while somebody types; the keys stay with the field until Enter.
            var size = Find<NumberField>(bar)[0];
            Click(window, size);
            Assert.True(size.IsFocused && bar.HasKeys);
            var focused = browser.Focused;
            size.SelectAll();
            window.KeyTextInput("9");
            window.KeyTextInput("6");
            window.KeyPress(Key.B, RawInputModifiers.None, PhysicalKey.B, "b");
            await page.PostAsync("/host/native/tool", State(1, "text", Text(9)));
            await Task.Delay(80);
            Assert.Equal(("96", focused), (size.Text, browser.Focused));
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await Until(() => browser.Focused > focused);
            var last = await LastAsync(page, "set", data => !data.GetProperty("live").GetBoolean());
            Assert.Equal((96, "size", "text"), (last.GetProperty("value").GetDouble(), last.GetProperty("key").GetString(), last.GetProperty("tool").GetString()));
            Assert.False(bar.HasKeys);
            Assert.DoesNotContain(page.Events, item => item.Name == "run");
            await page.PostAsync("/host/native/tool", State(last.GetProperty("n").GetInt32(), "text", Text(96, "Gibt es hier nicht")));

            // A list: its headings cannot be chosen, and a font that is missing is still named.
            var fonts = Find<ComboBox>(bar).Single();
            await Until(() => fonts.PlaceholderText == "Gibt es hier nicht");
            Assert.Null(fonts.SelectedItem);
            Assert.False(((ComboBoxItem)fonts.Items[0]!).IsEnabled);
            fonts.IsDropDownOpen = true;
            await Task.Delay(120);
            Assert.True(bar.HasKeys);
            await Shot(window, language, "22-tools-fonts");
            fonts.SelectedItem = fonts.Items.OfType<ComboBoxItem>().Single(item => item.Tag as string == "Nunito");
            fonts.IsDropDownOpen = false;
            last = await LastAsync(page, "set", data => data.GetProperty("key").GetString() == "font");
            Assert.Equal("Nunito", last.GetProperty("value").GetString());

            // A slider under the hand: one value at a time, the end always.
            var n = last.GetProperty("n").GetInt32();
            await page.PostAsync("/host/native/tool", State(n, "clone", new { size = 80, hardness = 0.5, opacity = 1, aligned = true, all = false }, on: ["source"]));
            await Until(() => Find<ValueSlider>(bar).Count == 3);
            await Shot(window, language, "23-tools-clone");
            var slider = Find<ValueSlider>(bar)[0];
            Point At(double place) => slider.TranslatePoint(new Point(7 + place * (slider.Bounds.Width - 14), 15), window)!.Value;
            var before = page.Events.Count(item => item.Name == "set");
            window.MouseDown(At(0.2), MouseButton.Left);
            for (var place = 0.25; place < 0.75; place += 0.05) window.MouseMove(At(place));
            await Until(() => page.Events.Count(item => item.Name == "set") > before);
            await page.PostAsync("/host/native/tool", State(n, "clone", new { size = 80, hardness = 0.5, opacity = 1, aligned = true, all = false }));
            await Task.Delay(100);
            Assert.Equal(before + 1, page.Events.Count(item => item.Name == "set"));
            Assert.True(slider.IsHeld && slider.Value > 0.65);
            window.MouseUp(At(0.75), MouseButton.Left);
            last = await LastAsync(page, "set", data => data.GetProperty("tool").GetString() == "clone" && !data.GetProperty("live").GetBoolean());
            Assert.InRange(last.GetProperty("value").GetDouble(), 400, 480);
            Assert.Equal(before + 2, page.Events.Count(item => item.Name == "set"));
            Press(Find<ToggleButton>(bar).First(button => AutomationProperties.GetName(button) == Say("Quelle setzen", "Set source")));
            Assert.False((await LastAsync(page, "set", data => data.GetProperty("key").GetString() == "source")).TryGetProperty("value", out _));
            Press(Command(bar, language, "zoomIn"));
            Assert.Equal("zoomIn", (await page.EventAsync("run")).GetProperty("id").GetString());

            // Options without a use are away, the panels of a narrow page have buttons, and a question of the page comes first.
            window.UseTheme("dark");
            n = page.Events.Where(item => item.Name == "set").Max(item => item.Data.GetProperty("n").GetInt32());
            object[] panels = [new { id = "colour", text = Say("Farbe", "Colour"), icon = "palette", on = false }, new { id = "layers", text = Say("Ebenen", "Layers"), icon = "layers", on = true }];
            await page.PostAsync("/host/native/tool", State(n, "shape", new { form = "star", fill = true, stroke = true, width = 6, radius = 0, points = 5 }, hidden: ["radius"], panels: panels));
            await Until(() => Find<NumberField>(bar).Count(field => field.IsEffectivelyVisible) == 2);
            await Shot(window, language, "24-tools-shape-dark");
            window.Width = window.MinWidth;
            await Task.Delay(100);
            await Shot(window, language, "25-tools-narrow-dark");
            window.Height = 560;
            await Task.Delay(100);
            Assert.True(column.GetVisualDescendants().OfType<Button>().Last(button => button.Tag as string is "fore" or "back").TranslatePoint(new Point(0, 26), window)!.Value.Y < 560, "the colours stay in a low window");
            await Shot(window, language, "26-tools-low-dark");
            Press(column.GetVisualDescendants().OfType<Button>().Single(button => button.Tag as string == "back"));
            Assert.Equal("back", (await page.EventAsync("colour")).GetProperty("id").GetString());
            Press(Find<ToggleButton>(bar).Single(button => AutomationProperties.GetName(button) == Say("Ebenen", "Layers")));
            Assert.Equal("layers", (await page.EventAsync("panel")).GetProperty("id").GetString());
            await page.PostAsync("/host/native/head", Head("dialog"));
            await Until(() => !bar.IsEnabled && !column.IsEnabled);
            await page.PostAsync("/host/native/head", Head());
            await page.PostAsync("/host/native/tool", State(99, "shape", new { form = "star" }, bare: true));
            await Until(() => !bar.IsVisible && !column.IsVisible);

            // A page that crashes: the bars are there again and wait.
            browser.Crash();
            Assert.True(bar.IsVisible && !bar.IsEnabled);
            window.ShowPlace(MainWindow.Place.Start);
            Assert.False(bar.IsVisible || column.IsVisible);
            window.UseTheme("light");
            window.Quit();
            await Until(() => !window.IsVisible);
        });
    }

    [Theory]
    [InlineData("m5 9-3 3 3 3", "M5,9 l-3 3 3 3"), InlineData("m 1.5,-2 L4 4", "M1.5,-2 L4 4"), InlineData("M5 9-3 3", "M5 9-3 3"), InlineData("m7 21-4.3-4.3c-1-1", "M7,21 l-4.3-4.3c-1-1"), InlineData("m2 2h5", "M2,2 h5")]
    public void A_part_of_an_icon_begins_at_its_own_place(string way, string alone) => Assert.Equal(alone, Sprites.Alone(way));

    [Fact]
    public async Task The_service_takes_only_tools_it_understands()
    {
        await using var app = new TestApp();
        using var page = await app.StartAsync();
        await page.PostTextAsync("/host/native/tools", Tools("de"));
        Assert.Equal(12, app.Host.Tools!.Tools.Count);
        Assert.All(app.Host.Tools.Tools.SelectMany(tool => tool.Options), option => Assert.True(option.IsWhole, option.Kind + option.Key));
        await page.PostAsync("/host/native/tool", State(3, "brush", new { size = 24 }));
        Assert.Equal((3, 24), (app.Host.Tool!.N, app.Host.Tool.Values["size"].GetInt32()));
        foreach (var (path, text) in new[] { ("tools", "{}"), ("tools", "{ \"tools\": [null] }"), ("tools", "{ \"tools\": [{ \"id\": \"a\", \"text\": \"A\", \"icon\": \"a\", \"hint\": \"\", \"options\": [null] }] }"), ("tool", "null"), ("tool", "{ \"n\": 1, \"id\": \"brush\" }") })
            Assert.Equal(HttpStatusCode.BadRequest, (await page.PostTextAsync("/host/native/" + path, text)).StatusCode);
    }

    private static List<Button> ToolsOf(ToolColumn column) => [.. column.GetVisualDescendants().OfType<Button>().Where(button => button.Tag is string and not ("fore" or "back"))];
    private static Button Active(ToolColumn column) => ToolsOf(column).Single(button => AutomationProperties.GetItemStatus(button) is { Length: > 0 });
    private static List<T> Find<T>(OptionBar bar) where T : Control => [.. bar.GetVisualDescendants().OfType<T>()];
    private static IEnumerable<MatIcon> Icons(Window window) => window.GetVisualDescendants().OfType<MatIcon>().Where(icon => icon.IsEffectivelyVisible);
    private static Button Command(OptionBar bar, string language, string id) => Find<Button>(bar).Single(button => AutomationProperties.GetName(button) == JsonSerializer.Deserialize<HeadMenus>(Menus(language), JsonSerializerOptions.Web)!.Find(id)!.Hint);

    private static void Click(Window window, Control control)
    {
        var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
    }

    private static async Task<JsonElement> LastAsync(TestPage page, string name, Func<JsonElement, bool> isIt)
    {
        await Until(() => page.Events.Any(item => item.Name == name && isIt(item.Data)));
        return page.Events.Last(item => item.Name == name && isIt(item.Data)).Data;
    }

    private sealed class Watch : TimeProvider
    {
        public TimeSpan Ahead { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Ahead.Ticks;
    }
}
