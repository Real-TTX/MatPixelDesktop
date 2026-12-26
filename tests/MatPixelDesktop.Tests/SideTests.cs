using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using MatDesktop;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Controls;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Imaging;
using MatPixelDesktop.Core.Models;
using SkiaSharp;
using Xunit;
using static MatPixelDesktop.Tests.WindowTests;

namespace MatPixelDesktop.Tests;

/// <summary>Colour, layers and history: what the page says of them, what the window draws, and what goes back.</summary>
public sealed class SideTests
{
    /// <summary>As the real editor sends it: side, layers, history and palette.</summary>
    private static JsonObject Fixture(string language) => JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", $"side-{language}.json")))!.AsObject();

    private static string Read(string name, string language) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", $"{name}-{language}.json"));

    private static object Tool(int n, string fore = "#1f6fa0", bool isBack = false, bool bare = false) => new
    {
        n, id = "brush", values = new { size = 24, hardness = 0.8, opacity = 1 }, hidden = Array.Empty<string>(), on = Array.Empty<string>(), zoom = "100 %", bare, panels = Array.Empty<object>(),
        colours = new[] { new { id = "fore", text = "Vordergrundfarbe", colour = fore, on = !isBack }, new { id = "back", text = "Hintergrundfarbe", colour = "#ffffff", on = isBack } }
    };

    private static object Head(string? typing = null, params string[] off) => new { off, on = new[] { "lockLayer" }, marks = new[] { "lockLayer", "switchMask" }, pictures = new[] { new { id = "a", name = "Strand", unsaved = false } }, active = "a", main = new { id = "export", text = "Exportieren", hint = "Exportieren" }, saving = "saved", text = "", typing };

    private static byte[] Png(int width, int height, string from, string to)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, height), [SKColor.Parse(from), SKColor.Parse(to)], SKShaderTileMode.Clamp) };
        canvas.DrawOval(width / 2f, height / 2f, width / 2.4f, height / 2.6f, paint);
        canvas.Flush();
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    // Some of the same colours stand in tests/js/color.test.js of MatPixel.
    [Fact]
    public void A_colour_means_the_same_here_and_in_the_page()
    {
        Assert.Equal(["#ff5470", "#ff5577", null, null, null], new[] { "FF5470", " #f57", "#12", "red", "#12345g" }.Select(Hsv.Hex));
        foreach (var hex in new[] { "#ff5470", "#1f6fa0", "#000000", "#ffffff", "#808080", "#00ff00", "#0000ff", "#123456", "#fedcba" }) Assert.Equal(hex, Hsv.From(hex, 77).ToHex());
        Assert.Equal((120, 1, 1), (Hsv.From("#00ff00").Hue, Hsv.From("#00ff00").Saturation, Hsv.From("#00ff00").Light));
        Assert.Equal(77, Hsv.From("#808080", 77).Hue);
    }

    [Fact]
    public void A_layer_falls_where_the_page_would_put_it()
    {
        LayerItem Row(string id, int depth = 0, bool? folded = null) => new(new LayerRow(id, id, depth, null, "", true, true, false, false, folded, null, null));
        // a, a group with b and c in it, d
        List<LayerItem> items = [Row("a"), Row("g", folded: false), Row("b", 1), Row("c", 1), Row("d")];
        string? Place(int from, double y) => LayerList.PlaceAt(items, from, y) is { } to ? $"{to.Item.Row.Id} {to.Where}" : null;
        Assert.Equal(["g above", "g into", "g into", "b above", "c below", "d below", "d below"], new[] { 1.1, 1.5, 1.9, 2.2, 3.8, 4.8, 9 }.Select(y => Place(0, y)));
        // Its own place, and that of what is in it, is the next one: nothing moves.
        Assert.Equal(["d above", "d above", "a above"], new[] { 1.5, 3.9, -2 }.Select(y => Place(1, y)));
        items[1].Show(items[1].Row with { Folded = true });
        Assert.Equal(["g into", "g below"], new[] { 1.5, 1.9 }.Select(y => Place(0, y)));
        items.RemoveRange(1, 4);
        Assert.Null(Place(0, 0.5));
    }

    [Theory]
    [InlineData("de"), InlineData("en")]
    public async Task The_window_draws_colour_layers_and_history(string language)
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
            var window = new MainWindow(app.Core, updater) { Width = 1360, Height = 860 };
            window.Show();
            var side = window.GetVisualDescendants().OfType<SideColumn>().Single();
            Assert.False(side.IsVisible);
            await window.NewAsync();
            await Until(() => FakeBrowser.Last?.Page is not null);
            var (browser, page) = (FakeBrowser.Last!, FakeBrowser.Last!.Page!);
            Assert.True(side.IsVisible && !side.IsEnabled);
            var data = Fixture(language);
            Task Send(string part) => page.PostTextAsync("/host/native/" + part, data[part]?.ToJsonString() ?? "null");
            await page.PostTextAsync("/host/native/menus", Read("menus", language));
            await page.PostAsync("/host/native/head", Head(null, "redo", "ungroup"));
            foreach (var part in new[] { "side", "layers", "history", "palette" }) await Send(part);
            await page.PostTextAsync("/host/native/tools", Read("tools", language));
            await page.PostAsync("/host/native/tool", Tool(0));
            await browser.SayAsync(Say("Strand", "Beach"), 1);
            await Until(() => side.IsEnabled && Rows(side).Count == 6);
            Assert.All(side.GetVisualDescendants().OfType<MatIcon>().Where(icon => icon.IsEffectivelyVisible), icon => Assert.True(icon.IsResolved, icon.Icon));
            Assert.Equal(Say("Wolken", "Clouds"), side.Layers.Items.Single(item => item.IsActive).Row.Name);

            // The rows one sees ask for their pictures, once.
            var asked = await LastAsync(page, "small", _ => true);
            Assert.Equal(["p1", "p2", "p3", "p4", "p5"], asked.GetProperty("names").EnumerateArray().Select(name => name.GetString()).Order());
            string[] colours = ["#e4572e", "#ffc857", "#17bebb", "#ffffff", "#1f6fa0"];
            for (var i = 0; i < 5; i++) await page.PutAsync($"/host/native/small/p{i + 1}", Png(96, 64, colours[i], "#2e282a"));
            await Until(() => side.Layers.Items.Count(item => item.Picture is not null) == 4 && side.Layers.Items.Any(item => item.Mask is not null));
            Assert.Single(page.Events, item => item.Name == "small");
            await Shot(window, language, "30-side");

            // A colour: the wheel moves one value at a time, the end always arrives, and a grey keeps its hue.
            var wheel = side.GetVisualDescendants().OfType<ColourWheel>().Single();
            Point On(Control control, double x, double y) => control.TranslatePoint(new Point(control.Bounds.Width * x, control.Bounds.Height * y), window)!.Value;
            await Until(() => window.InputHitTest(On(wheel, 0.5, 0.2)) == wheel);
            window.MouseDown(On(wheel, 0.5, 0.2), MouseButton.Left);
            await Until(() => page.Events.Any(item => item.Name == "paint"));
            window.MouseMove(On(wheel, 0.7, 0.5));
            window.MouseMove(On(wheel, 0.9, 0.5));
            window.MouseUp(On(wheel, 0.95, 0.5), MouseButton.Left);
            await Until(() => page.Events.Count(item => item.Name == "paint") == 2);
            var painted = page.Events.Last(item => item.Name == "paint").Data;
            Assert.Equal(("fore", wheel.Colour.ToHex(), 2), (painted.GetProperty("id").GetString(), painted.GetProperty("colour").GetString(), painted.GetProperty("n").GetInt32()));
            Assert.InRange(wheel.Colour.Hue, 85, 95);
            Assert.Equal(wheel.Colour.ToHex(), side.GetVisualDescendants().OfType<HexField>().Single().Text!.ToLowerInvariant());
            await page.PostAsync("/host/native/tool", Tool(2, "#808080"));
            await Until(() => wheel.Colour.Saturation == 0);
            Assert.InRange(wheel.Colour.Hue, 85, 95);

            // The digits: the keys stay with the field until Enter, and nothing of the window runs.
            var (hex, focused) = (side.GetVisualDescendants().OfType<HexField>().Single(), browser.Focused);
            Click(window, hex);
            hex.SelectAll();
            window.KeyTextInput("e4572e");
            window.KeyPress(Key.B, RawInputModifiers.None, PhysicalKey.B, "b");
            painted = await LastAsync(page, "paint", item => item.GetProperty("colour").GetString() == "#e4572e");
            Assert.Equal((3, focused, true), (painted.GetProperty("n").GetInt32(), browser.Focused, side.HasKeys));
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await Until(() => browser.Focused > focused);
            Assert.False(side.HasKeys);
            Assert.DoesNotContain(page.Events, item => item.Name == "run");
            await page.PostAsync("/host/native/tool", Tool(3, "#e4572e"));
            await Task.Delay(60);
            Press(Named<Button>(side, "#1F6FA0"));
            Assert.Equal(("#1f6fa0", 4), Pair(await LastAsync(page, "paint", item => item.GetProperty("n").GetInt32() == 4), "colour"));
            Press(Named<Button>(side, Say("Farben tauschen (X)", "Swap colours (X)")));
            Assert.Equal("swap", (await LastAsync(page, "run", _ => true)).GetProperty("id").GetString());

            // What the page says of the layers waits until it has answered: a row never jumps back.
            await page.PostAsync("/host/native/tool", Tool(4));
            await Task.Delay(60);
            var boat = Tile(side, Say("Boot", "Boat"));
            Click(window, boat.NameText);
            Assert.Equal(("activate", 5), Pair(await LastAsync(page, "layer", _ => true), "act"));
            Assert.Equal(boat.Item, side.Layers.Items.Single(item => item.IsActive));
            await Send("layers");
            await Task.Delay(80);
            Assert.True(boat.Item!.IsActive);
            data["layers"]!["active"] = "l1";
            data["layers"]!["blend"] = "normal";
            data["layers"]!["opacity"] = 1;
            await Send("layers");
            await page.PostAsync("/host/native/tool", Tool(5));
            var opacity = Named<ValueSlider>(side, Say("Deckkraft", "Opacity"));
            await Until(() => opacity.Value == 1);
            var tileBefore = Tile(side, Say("Boot", "Boat"));
            Assert.Same(boat, tileBefore);

            // The buttons of a row, and a double click.
            var n = 5;
            async Task Does(string act, string id, Action run)
            {
                run();
                var told = await LastAsync(page, "layer", item => item.GetProperty("n").GetInt32() == n + 1);
                Assert.Equal((act, id), (told.GetProperty("act").GetString(), told.GetProperty("id").GetString()));
                await page.PostAsync("/host/native/tool", Tool(++n));
                await Task.Delay(50);
            }
            Button Of(string layer, string german, string english) => Named<Button>(Tile(side, layer), Say(german, english));
            var (sky, clouds) = (Say("Himmel", "Sky"), Say("Wolken", "Clouds"));
            await Does("eye", "l1", () => Press(Of(Say("Boot", "Boat"), "Ebene ausblenden", "Hide layer")));
            await Does("eye", "l0", () => Press(Of(Say("Helligkeit und Kontrast", "Brightness and contrast"), "Ebene ausblenden", "Hide layer")));
            await Does("fold", "l2", () => Press(Of(Say("Gruppe", "Group"), "Zuklappen", "Collapse")));
            await Does("unlock", "l3", () => Press(Of(sky, "Entsperren", "Unlock")));
            await Does("effects", "l1", () => Press(Of(Say("Boot", "Boat"), "Effekte", "Effects")));
            await Does("mask", "l4", () => Press(Of(clouds, "Auf die Maske malen: Schwarz verdeckt, Weiß zeigt", "Paint on the mask: black hides, white shows")));
            await Does("activate", "l4", () => Click(window, Tile(side, clouds).NameText));
            await Does("name", "l4", () => Click(window, Tile(side, clouds).NameText));
            await Task.Delay(700);
            await Does("activate", "l3", () => Click(window, Tile(side, sky).Picture));
            await Does("open", "l3", () => Click(window, Tile(side, sky).Picture));

            // How the active one is mixed.
            data["layers"]!["active"] = "l4";
            await Send("layers");
            await Until(() => side.Layers.Items[4].IsActive);
            window.MouseDown(On(opacity, 0.9, 0.5), MouseButton.Left);
            window.MouseMove(On(opacity, 0.7, 0.5));
            window.MouseUp(On(opacity, 0.5, 0.5), MouseButton.Left);
            var mixed = await LastAsync(page, "mix", item => !item.GetProperty("live").GetBoolean());
            Assert.Equal(("l4", "opacity", 0.5), (mixed.GetProperty("id").GetString(), mixed.GetProperty("key").GetString(), mixed.GetProperty("value").GetDouble()));
            await page.PostAsync("/host/native/tool", Tool(n = mixed.GetProperty("n").GetInt32()));
            var blend = side.GetVisualDescendants().OfType<ChoiceBox>().Single();
            Assert.DoesNotContain(blend.Items.OfType<ComboBoxItem>(), item => item.Tag as string == "through");
            blend.IsDropDownOpen = true;
            await Task.Delay(120);
            Assert.True(side.HasKeys);
            await Shot(window, language, "31-side-blend");
            blend.SelectedItem = blend.Items.OfType<ComboBoxItem>().Single(item => item.Tag as string == "multiply");
            blend.IsDropDownOpen = false;
            mixed = await LastAsync(page, "mix", item => item.GetProperty("key").GetString() == "blend");
            Assert.Equal("multiply", mixed.GetProperty("value").GetString());
            await page.PostAsync("/host/native/tool", Tool(n = mixed.GetProperty("n").GetInt32()));

            // Dragging: a line shows where it would fall, a frame that it goes into a group.
            Control line = side.Layers.Children[1], frame = side.Layers.Children[2];
            window.MouseDown(On(Tile(side, Say("Meer", "Sea")).Picture, 0.5, 0.5), MouseButton.Left);
            window.MouseMove(On(Tile(side, Say("Boot", "Boat")).Picture, 0.5, 0.1));
            Assert.True(line.IsVisible && !frame.IsVisible && side.Layers.Items[5].IsDragged);
            await Shot(window, language, "32-side-drag");
            window.MouseMove(On(Tile(side, Say("Gruppe", "Group")), 0.3, 0.5));
            Assert.True(frame.IsVisible && !line.IsVisible);
            await Shot(window, language, "33-side-drag-into");
            window.MouseUp(On(Tile(side, Say("Gruppe", "Group")), 0.3, 0.5), MouseButton.Left);
            var moved = await LastAsync(page, "move", _ => true);
            Assert.Equal(("l5", "l2", "into"), (moved.GetProperty("id").GetString(), moved.GetProperty("to").GetString(), moved.GetProperty("where").GetString()));
            Assert.False(line.IsVisible || frame.IsVisible || side.Layers.Items[5].IsDragged);
            await page.PostAsync("/host/native/tool", Tool(n = moved.GetProperty("n").GetInt32()));
            await Task.Delay(50);

            // The menu of another layer: it becomes the active one first.
            var at = On(Tile(side, Say("Meer", "Sea")).NameText, 0.5, 0.5);
            window.MouseDown(at, MouseButton.Right);
            window.MouseUp(at, MouseButton.Right);
            Assert.Equal(("activate", n + 1), Pair(await LastAsync(page, "layer", item => item.GetProperty("n").GetInt32() == n + 1), "act"));
            Assert.False(side.HasKeys, $"{side.IsTyping} {blend.IsDropDownOpen} {side.Layers.Items.Single(item => item.IsActive).Row.Id}");
            data["layers"]!["active"] = "l5";
            await Send("layers");
            await page.PostAsync("/host/native/tool", Tool(++n));
            await Until(() => side.HasKeys);
            await Shot(window, language, "34-side-menu");
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await Until(() => !side.HasKeys);

            // The buttons below, on or off as the page says.
            var before = page.Events.Count(item => item.Name == "run");
            Press(Named<Button>(side, Say("Neue Ebene (Strg+Umschalt+N)", "New layer (Ctrl+Shift+N)")));
            await Until(() => page.Events.Count(item => item.Name == "run") == before + 1);
            Assert.Equal("addLayer", page.Events.Last(item => item.Name == "run").Data.GetProperty("id").GetString());

            // The history.
            window.UseTheme("dark");
            await page.PostAsync("/host/native/tool", Tool(n, "#00ff00"));
            await Shot(window, language, "35-side-dark");
            var tabs = side.GetVisualDescendants().OfType<TabControl>().Single();
            tabs.SelectedIndex = 1;
            // The rows are there with the first layout, not with the list.
            List<Button> Steps() => [.. side.GetVisualDescendants().OfType<HistoryList>().SelectMany(list => list.GetVisualDescendants().OfType<Button>()).Where(button => button.Content is MatIconLabel)];
            await Until(() => Steps().Count == 17);
            await Shot(window, language, "36-side-history-dark");
            var steps = Steps();
            Assert.Equal((17, 0.45, 1.0), (steps.Count, steps[16].Opacity, steps[15].Opacity));
            Press(steps[2]);
            Assert.Equal((2, ++n), ((await LastAsync(page, "step", _ => true)).GetProperty("index").GetInt32(), page.Events.Last(item => item.Name == "step").Data.GetProperty("n").GetInt32()));
            data["history"]!["index"] = 2;
            await Send("history");
            await page.PostAsync("/host/native/tool", Tool(n));
            await Until(() => steps[3].Opacity < 1);
            Assert.False(Named<Button>(side, Say("Wiederholen (Strg+Y)", "Redo (Ctrl+Y)")).IsEnabled);
            tabs.SelectedIndex = 0;

            // A low and narrow window: the column comes by a button, a colour opens it, and it can be pulled wider.
            (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
            await Until(() => !side.IsVisible);
            await Shot(window, language, "37-side-narrow-dark");
            Press(Named<Button>(window.GetVisualDescendants().OfType<ToolColumn>().Single(), "Vordergrundfarbe"));
            await Until(() => side.IsVisible);
            await Shot(window, language, "38-side-low-dark");
            var toggle = Named<Button>(window.GetVisualDescendants().OfType<OptionBar>().Single(), Say("Farbe und Ebenen", "Colour and layers"));
            Press(toggle);
            await Until(() => !side.IsVisible);
            (window.Width, window.Height) = (1360, 860);
            await Until(() => side.IsVisible && side.Bounds.Height > 600);
            var edge = side.TranslatePoint(new Point(3, 300), window)!.Value;
            await Until(() => window.InputHitTest(edge) is Border { Width: 6 });
            window.MouseDown(edge, MouseButton.Left);
            window.MouseMove(edge.WithX(edge.X - 60));
            window.MouseUp(edge.WithX(edge.X - 60), MouseButton.Left);
            Assert.Equal((340, 340), (side.Width, app.Core.Settings.Read().SideWidth));

            // A question of the page comes first; without bars and without a picture the column has nothing to say.
            await page.PostAsync("/host/native/head", Head("dialog"));
            await Until(() => !side.IsEnabled);
            await page.PostAsync("/host/native/tool", Tool(n + 1, bare: true));
            await Until(() => !side.IsVisible);
            await page.PostTextAsync("/host/native/layers", "null");
            await Until(() => side.Layers.Items.Count == 0);
            browser.Crash();
            Assert.True(side.IsVisible && !side.IsEnabled);
            window.UseTheme("light");
            window.Quit();
            await Until(() => !window.IsVisible);
        });
    }

    [Fact]
    public async Task Hundreds_of_layers_make_only_the_rows_one_sees()
    {
        await InWindowAsync(async () =>
        {
            App.UseLanguage("de");
            var asked = new List<string[]>();
            var orders = new ToolOrders((name, data) =>
            {
                if (name == "small") asked.Add([.. JsonSerializer.SerializeToElement(data).GetProperty("names").EnumerateArray().Select(item => item.GetString()!)]);
                return true;
            });
            var list = new LayerList(orders);
            var window = new Window { Width = 280, Height = 480, Content = list };
            window.Show();
            LayerState State(int count, int active) => new($"l{active}", false, "normal", 1, false, [.. Enumerable.Range(0, count).Select(i => new LayerRow($"l{i}", $"Ebene {i}", 0, null, "", true, true, false, false, null, $"p{i}", null))], []);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            list.Show(State(500, 0));
            await Until(() => asked.Count > 0);
            Assert.InRange(Tiles(list).Count, 10, 20);
            Assert.InRange(asked[0].Length, 10, 20);
            Assert.True(watch.ElapsedMilliseconds < 3000, $"{watch.ElapsedMilliseconds} ms");
            // The active one comes into sight, and its row asks for its picture.
            list.Show(State(500, 400));
            await Until(() => asked[^1].Contains("p400"));
            Assert.InRange(Tiles(list).Count, 10, 30);
            Assert.Contains(Tiles(list), tile => tile.Item is { IsActive: true, Row.Id: "l400" });
            // One layer less: the others stay the same.
            var kept = list.Items[400];
            var state = State(500, 400);
            list.Show(state with { Rows = [.. state.Rows.Where(row => row.Id != "l3")] });
            Assert.Same(kept, list.Items[399]);
            Assert.Equal(499, list.Items.Count);
            window.Close();
        });

        static List<LayerTile> Tiles(LayerList list) => [.. list.GetVisualDescendants().OfType<LayerTile>().Where(tile => tile.IsEffectivelyVisible)];
    }

    [Fact]
    public async Task The_service_takes_only_a_column_it_understands()
    {
        await using var app = new TestApp();
        using var page = await app.StartAsync();
        Assert.Contains("\"side\"", page.Html.Replace("&quot;", "\"", StringComparison.Ordinal), StringComparison.Ordinal);
        var data = Fixture("de");
        foreach (var part in new[] { "side", "layers", "history", "palette" }) Assert.Equal(HttpStatusCode.NoContent, (await page.PostTextAsync("/host/native/" + part, data[part]!.ToJsonString())).StatusCode);
        Assert.Equal((17, 7, 6, 17), (app.Host.Side!.Blends.Count, app.Host.Side.Layers.Count, app.Host.Layers!.Rows.Count, app.Host.History!.Steps.Count));
        Assert.Equal(HttpStatusCode.NoContent, (await page.PostTextAsync("/host/native/layers", "null")).StatusCode);
        Assert.Null(app.Host.Layers);
        await page.PutAsync("/host/native/small/p7", Png(8, 8, "#ff0000", "#0000ff"));
        Assert.Contains("p7", app.Host.Small.Keys);
        var broken = data["layers"]!.DeepClone();
        broken["rows"]!.AsArray().Add(null);
        foreach (var (path, text) in new[] { ("side", "null"), ("side", "{}"), ("layers", "{}"), ("layers", broken.ToJsonString()), ("history", "{ \"index\": 0, \"steps\": [null] }"), ("palette", "{ \"colours\": null }") })
            Assert.Equal(HttpStatusCode.BadRequest, (await page.PostTextAsync("/host/native/" + path, text)).StatusCode);
    }

    private static List<LayerTile> Rows(SideColumn side) => [.. side.GetVisualDescendants().OfType<LayerTile>().Where(tile => tile.IsEffectivelyVisible)];
    private static LayerTile Tile(SideColumn side, string name) => Rows(side).Single(tile => tile.NameText.Text == name);
    private static T Named<T>(Visual part, string name) where T : Control => part.GetVisualDescendants().OfType<T>().Single(control => control.IsEffectivelyVisible && AutomationProperties.GetName(control) == name);
    private static (string? Value, int N) Pair(JsonElement data, string key) => (data.GetProperty(key).GetString(), data.GetProperty("n").GetInt32());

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
}
