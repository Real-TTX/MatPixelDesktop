using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using MatDesktop;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Controls;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Dialogs;
using Xunit;
using static MatPixelDesktop.Tests.WindowTests;

namespace MatPixelDesktop.Tests;

/// <summary>The values beside the picture and the dialogs: forms of the editor, drawn by the window.</summary>
public sealed class FormTests
{
    /// <summary>As the real editor sends them: by the name of the form, with form, state and counts.</summary>
    private static JsonObject Fixture(string language) => JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", $"forms-{language}.json")))!.AsObject();

    private static string Read(string name, string language) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", $"{name}-{language}.json"));

    private static object Tool(int n) => new
    {
        n, id = "brush", values = new { size = 24, hardness = 0.8, opacity = 1 }, hidden = Array.Empty<string>(), on = Array.Empty<string>(), zoom = "100 %", bare = false, panels = Array.Empty<object>(),
        colours = new[] { new { id = "fore", text = "Vordergrundfarbe", colour = "#1f6fa0", on = true }, new { id = "back", text = "Hintergrundfarbe", colour = "#ffffff", on = false } }
    };

    private static object Head(string? typing = null) => new { off = Array.Empty<string>(), on = Array.Empty<string>(), marks = Array.Empty<string>(), pictures = new[] { new { id = "a", name = "Strand", unsaved = false } }, active = "a", main = new { id = "export", text = "Exportieren", hint = "Exportieren" }, saving = "saved", text = "", typing };

    // The same numbers stand in tests/js/scale.test.js of MatPixel.
    [Fact]
    public void A_value_is_written_as_in_the_page()
    {
        static string Write(double value, string unit = "", double times = 1, int digits = 0, bool signed = false) => new ToolOption("slider", "x", "x", Unit: unit, Times: times, Digits: digits, Signed: signed).Write(value);
        Assert.Equal(["+5", "−5", "0", "0", "−30°", "90°", "1.00", "0.35", "−6 px", "24 px", "80 %"],
            [Write(5, signed: true), Write(-5, signed: true), Write(0, signed: true), Write(-0.4, signed: true), Write(-30, "°", signed: true), Write(90, "°"), Write(1, digits: 2), Write(0.35, digits: 2), Write(-6, "px"), Write(24, "px"), Write(0.8, "%", 100)]);
    }

    // Calculated with core/adjust.js of MatPixel.
    [Fact]
    public void A_curve_is_the_same_as_in_the_page()
    {
        var table = Curves.Table([new(0, 10), new(60, 30), new(128, 190), new(200, 180), new(255, 255)]);
        foreach (var (x, y) in new[] { (5, 11.5709), (30, 18.1204), (60, 30), (90, 101.4182), (128, 190), (150, 187.7696), (190, 180.5251), (230, 212.4568) }) Assert.Equal(y, table[x], 3);
        Assert.Equal(Enumerable.Range(0, 256).Select(x => (double)x), Curves.Table([new(0, 0), new(255, 255)]).Select(y => Math.Round(y, 6)));
    }

    private sealed record Stage(MainWindow Window, FakeBrowser Browser, TestPage Page, SideColumn Side, JsonObject Data, Func<string, string, string> Say);

    /// <summary>The window with a picture and everything around it.</summary>
    private static async Task OnStageAsync(string language, double height, Func<Stage, Task> run)
    {
        await using var app = new TestApp();
        await InWindowAsync(async () =>
        {
            App.UseLanguage(language);
            App.UseTheme("light");
            FakeBrowser.Last = null;
            Browsers.Make = options => new FakeBrowser(options);
            using var updater = new Updater(app.Core);
            var window = new MainWindow(app.Core, updater) { Width = 1360, Height = height };
            window.Show();
            await window.NewAsync();
            await Until(() => FakeBrowser.Last?.Page is not null);
            var (browser, page) = (FakeBrowser.Last!, FakeBrowser.Last!.Page!);
            var side = JsonNode.Parse(Read("side", language))!.AsObject();
            await page.PostTextAsync("/host/native/menus", Read("menus", language));
            await page.PostAsync("/host/native/head", Head());
            foreach (var part in new[] { "side", "layers", "history", "palette" }) await page.PostTextAsync("/host/native/" + part, side[part]!.ToJsonString());
            await page.PostTextAsync("/host/native/tools", Read("tools", language));
            await page.PostAsync("/host/native/tool", Tool(0));
            await browser.SayAsync("Strand", 1);
            var column = window.GetVisualDescendants().OfType<SideColumn>().Single();
            await Until(() => column.IsEnabled && column.Layers.Items.Count == 6);
            await run(new Stage(window, browser, page, column, Fixture(language), (german, english) => language == "de" ? german : english));
            window.Quit();
        });
    }

    private static async Task ShowCardAsync(Stage stage, string name)
    {
        var one = stage.Data[name]!;
        await stage.Page.PostTextAsync("/host/native/card", one["form"]!.ToJsonString());
        await stage.Page.PostTextAsync("/host/native/values", one["state"]!.ToJsonString());
        await stage.Page.PostTextAsync("/host/native/counts", one["counts"]?.ToJsonString() ?? "null");
        await Until(() => stage.Side.Values.Card?.Id == name && stage.Side.Values.Form!.IsVisible && stage.Side.Values.Bounds.Height > 40);
        await Task.Delay(60);
    }

    private static Task SetValuesAsync(Stage stage, string name, params (string Key, JsonNode? Value)[] changes)
    {
        var state = stage.Data[name]!["state"]!.DeepClone().AsObject();
        foreach (var (key, value) in changes) state["values"]![key] = value;
        return stage.Page.PostTextAsync("/host/native/values", state.ToJsonString());
    }

    [Theory]
    [InlineData("de"), InlineData("en")]
    public Task The_values_stand_in_the_column(string language) => OnStageAsync(language, 860, async stage =>
    {
        var (window, browser, page, side, _, say) = stage;
        var wheel = side.GetVisualDescendants().OfType<ColourWheel>().Single();
        await ShowCardAsync(stage, "light");
        Assert.False(wheel.IsEffectivelyVisible);
        Assert.True(side.Layers.IsEffectivelyVisible && side.Layers.Bounds.Height > 100);
        Assert.Contains(say("Helligkeit und Kontrast", "Brightness and contrast"), Texts(side));
        Assert.All(side.GetVisualDescendants().OfType<MatIcon>().Where(icon => icon.IsEffectivelyVisible), icon => Assert.True(icon.IsResolved, icon.Icon));
        await Shot(window, language, "50-light");

        // One value on its way at a time, and the end always arrives.
        var slider = side.GetVisualDescendants().OfType<ValueSlider>().First(one => one.IsEffectivelyVisible && AutomationProperties.GetName(one) == say("Helligkeit", "Brightness"));
        Point On(Control control, double x, double y = 0.5) => control.TranslatePoint(new Point(control.Bounds.Width * x, control.Bounds.Height * y), window)!.Value;
        window.MouseDown(On(slider, 0.6), MouseButton.Left);
        await Until(() => page.Events.Any(item => item.Name == "value"));
        window.MouseMove(On(slider, 0.7));
        window.MouseMove(On(slider, 0.8));
        window.MouseUp(On(slider, 0.75), MouseButton.Left);
        await Until(() => page.Events.Count(item => item.Name == "value") == 2);
        var sent = page.Events.Last(item => item.Name == "value").Data;
        Assert.Equal(("light", "brightness", false, 2), (sent.GetProperty("form").GetString(), sent.GetProperty("key").GetString(), sent.GetProperty("live").GetBoolean(), sent.GetProperty("n").GetInt32()));
        var value = sent.GetProperty("value").GetDouble();
        Assert.InRange(value, 40, 60);
        Assert.Contains("+" + value, Texts(side));

        // What the page said before the order does not move the slider back.
        await SetValuesAsync(stage, "light", ("brightness", 0));
        await Task.Delay(80);
        Assert.Contains("+" + value, Texts(side));
        await SetValuesAsync(stage, "light", ("brightness", 33));
        await page.PostAsync("/host/native/tool", Tool(2));
        await Until(() => Texts(side).Contains("+33"));
        Assert.True(browser.Focused > 0);

        Press(Named<Button>(side, say("Zurücksetzen", "Reset")));
        await Until(() => page.Events.Any(item => item.Name == "press"));
        Assert.Equal("light reset 3", Pressed(page));
        await page.PostAsync("/host/native/tool", Tool(3));

        foreach (var name in new[] { "levels", "curves", "fill", "effects", "noise" })
        {
            await ShowCardAsync(stage, name);
            Assert.All(side.GetVisualDescendants().OfType<MatIcon>().Where(icon => icon.IsEffectivelyVisible), icon => Assert.True(icon.IsResolved, icon.Icon));
            Assert.True(side.Layers.Bounds.Height > 100, name);
            await Shot(window, language, "51-" + name);
        }
        window.UseTheme("dark");
        await ShowCardAsync(stage, "curves");
        await Shot(window, language, "52-curves-dark");
        window.UseTheme("light");

        // Room for both, and a narrow window where the column comes for the values only.
        window.Height = 1100;
        await Until(() => wheel.IsEffectivelyVisible && side.Values.IsEffectivelyVisible);
        await Shot(window, language, "53-high");
        (window.Width, window.Height) = (820, 700);
        await Until(() => side.Bounds.Height < 640 && side.IsVisible && side.Values.IsEffectivelyVisible);
        await Shot(window, language, "54-narrow");
        Press(Named<Button>(side.Values, say("Schließen", "Close")));
        await Until(() => Pressed(page) == "curves close 4");
        await page.PostTextAsync("/host/native/card", "null");
        await page.PostTextAsync("/host/native/values", "null");
        await page.PostAsync("/host/native/tool", Tool(4));
        await Until(() => !side.IsVisible);
    });

    [Fact]
    public Task A_curve_is_drawn_with_the_hand_and_the_keys() => OnStageAsync("de", 860, async stage =>
    {
        var (window, browser, page, side, _, _) = stage;
        await ShowCardAsync(stage, "curves");
        var curve = side.GetVisualDescendants().OfType<CurveField>().Single();
        Point At(double x, double y) => curve.TranslatePoint(new Point(8 + x / 255 * (curve.Bounds.Width - 16), 8 + (1 - y / 255) * (curve.Bounds.Height - 16)), window)!.Value;
        async Task<string> SentAsync(int n)
        {
            await Until(() => page.Events.Any(item => item.Data.TryGetProperty("n", out var number) && number.GetInt32() == n));
            var sent = page.Events.Last(item => item.Data.TryGetProperty("n", out var number) && number.GetInt32() == n).Data;
            await page.PostAsync("/host/native/tool", Tool(n));
            await Task.Delay(60);
            return $"{sent.GetProperty("live")} {sent.GetProperty("value").GetProperty("channel")} {sent.GetProperty("value").GetProperty("points").GetRawText()}";
        }
        window.MouseDown(At(100, 150), MouseButton.Left);
        Assert.Equal("True all [[0,0],[100,150],[255,255]]", await SentAsync(1));
        window.MouseMove(At(90, 170));
        Assert.Equal("True all [[0,0],[90,170],[255,255]]", await SentAsync(2));
        window.MouseUp(At(90, 170), MouseButton.Left);
        Assert.Equal("False all [[0,0],[90,170],[255,255]]", await SentAsync(3));

        // The arrows move the point; the commands of the editor go on, and a click elsewhere gives the keys back.
        Assert.True(curve.IsFocused && side.HasKeys);
        window.KeyPress(Key.Right, RawInputModifiers.Shift, PhysicalKey.ArrowRight, null);
        Assert.Equal("False all [[0,0],[100,170],[255,255]]", await SentAsync(4));
        window.KeyPress(Key.Z, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control, PhysicalKey.Z, "z");
        await Until(() => page.Events.Any(item => item.Name == "run"));
        Assert.Equal("undo", page.Events.Last(item => item.Name == "run").Data.GetProperty("id").GetString());

        // Pulled out of the field it goes, and so it does with the right button and with Delete.
        window.MouseDown(At(100, 170), MouseButton.Left);
        await SentAsync(5);
        window.MouseMove(At(100, 320));
        Assert.Equal("True all [[0,0],[255,255]]", await SentAsync(6));
        window.MouseUp(At(100, 320), MouseButton.Left);
        Assert.Equal("False all [[0,0],[255,255]]", await SentAsync(7));

        // Every colour has a curve of its own.
        var tabs = side.Values.GetVisualDescendants().OfType<ToggleButton>().Where(one => one.Tag is "all" or "red" or "green" or "blue").ToList();
        Assert.Equal(4, tabs.Count);
        Press(tabs[1]);
        window.MouseDown(At(50, 90), MouseButton.Left);
        Assert.StartsWith("True red [[0,0],[50,90]", await SentAsync(8), StringComparison.Ordinal);
        window.MouseUp(At(50, 90), MouseButton.Left);
        await SentAsync(9);
        window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Assert.Equal("False red [[0,0],[255,255]]", await SentAsync(10));
        var before = browser.Focused;
        Click(window, side.Layers);
        await Until(() => !side.HasKeys && browser.Focused > before);
    });

    [Fact]
    public Task A_colour_of_an_effect_has_its_wheel() => OnStageAsync("de", 860, async stage =>
    {
        var (window, _, page, side, _, _) = stage;
        await ShowCardAsync(stage, "effects");
        var button = side.Values.GetVisualDescendants().OfType<ColourButton>().First(one => one.IsEffectivelyVisible);
        Click(window, button);
        await Until(() => side.HasKeys);
        await Shot(window, "de", "55-effect-colour");
        var popup = (Control)((Flyout)button.Flyout!).Content!;
        var hex = popup.GetVisualDescendants().OfType<HexField>().Single();
        Click(window, hex);
        await Until(() => hex.IsFocused);
        hex.SelectAll();
        window.KeyTextInput("0a8c3c");
        await Until(() => page.Events.Any(item => item.Name == "value" && item.Data.GetProperty("value").GetString() == "#0a8c3c"));
        button.Flyout!.Hide();
        await Until(() => !side.HasKeys);
        // A part that is off shows nothing of itself.
        var glow = side.Values.GetVisualDescendants().OfType<CheckBox>().Count(one => one.IsEffectivelyVisible);
        Assert.Equal(3, glow);
        Assert.Single(side.Values.GetVisualDescendants().OfType<ColourButton>(), one => one.IsEffectivelyVisible);
    });

    private static Task AskAsync(Stage stage, params string[] names) => AskAsync(stage, "", false, names);

    private static async Task AskAsync(Stage stage, string problem, bool isBusy, params string[] names)
    {
        JsonNode State(string name)
        {
            var state = stage.Data[name]!["state"]!.DeepClone();
            (state["problem"], state["busy"]) = (problem, isBusy);
            return state;
        }
        await stage.Page.PostAsync("/host/native/head", Head(names.Length > 0 ? "dialog" : null));
        await stage.Page.PostTextAsync("/host/native/dialogs", new JsonObject { ["dialogs"] = new JsonArray([.. names.Select(name => stage.Data[name]!["form"]!.DeepClone())]) }.ToJsonString());
        await stage.Page.PostTextAsync("/host/native/answers", new JsonObject { ["answers"] = new JsonArray([.. names.Select(State)]) }.ToJsonString());
        await Until(() => Open(stage.Window).Select(dialog => dialog.Form.Id).SequenceEqual(names));
    }

    private static List<FormDialog> Open(Window window) => [.. window.OwnedWindows.OfType<FormDialog>().Where(dialog => dialog.IsVisible).SelectMany(dialog => new[] { dialog }.Concat(Open(dialog)))];

    [Theory]
    [InlineData("de"), InlineData("en")]
    public Task What_the_editor_asks_is_a_window(string language) => OnStageAsync(language, 860, async stage =>
    {
        var (window, _, page, _, _, say) = stage;
        foreach (var name in new[] { "new", "imageSize", "canvasSize", "export", "close", "rename", "shortcuts" })
        {
            await AskAsync(stage, name);
            var dialog = Open(window).Single();
            Assert.Equal(stage.Data[name]!["form"]!["title"]!.GetValue<string>(), dialog.Title);
            Assert.All(dialog.GetVisualDescendants().OfType<MatIcon>().Where(icon => icon.IsEffectivelyVisible), icon => Assert.True(icon.IsResolved, icon.Icon));
            await Shot(dialog, language, "60-" + name);
            await AskAsync(stage);
        }
        window.UseTheme("dark");
        await AskAsync(stage, "new");
        await Shot(Open(window).Single(), language, "61-new-dark");
        window.UseTheme("light");
        await AskAsync(stage, say("Gib eine Breite von 1 bis 32768 ein.", "Enter a width from 1 to 32768."), false, "new");
        await Until(() => Texts(Open(window).Single()).Contains(say("Gib eine Breite von 1 bis 32768 ein.", "Enter a width from 1 to 32768.")));
        await Shot(Open(window).Single(), language, "62-problem");
        await AskAsync(stage);
        Assert.DoesNotContain(page.Events, item => item.Name == "press");
    });

    [Fact]
    public Task The_answers_go_back() => OnStageAsync("de", 860, async stage =>
    {
        var (window, _, page, _, _, _) = stage;
        await AskAsync(stage, "new");
        var dialog = Open(window).Single();
        // It begins in the first field, with its text chosen: typing replaces it.
        var width = dialog.GetVisualDescendants().OfType<NumberField>().First();
        await Until(() => width.IsFocused);
        dialog.KeyTextInput("640");
        dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await Until(() => page.Events.Any(item => item.Name == "press"));
        // The value for good comes before the button.
        var orders = page.Events.Where(item => item.Name is "value" or "press").ToList();
        Assert.Equal("press", orders[^1].Name);
        Assert.Equal((640, false), (orders[^2].Data.GetProperty("value").GetDouble(), orders[^2].Data.GetProperty("live").GetBoolean()));
        var last = orders[^1].Data.GetProperty("n").GetInt32();
        Assert.Equal($"new ok {last}", Pressed(page));

        // While it is done nobody can press or close anything.
        await AskAsync(stage, "", true, "new");
        await page.PostAsync("/host/native/tool", Tool(last));
        await Until(() => !dialog.View.IsEnabled);
        dialog.Close();
        Assert.True(dialog.IsVisible);
        await AskAsync(stage, "", false, "new");
        await Until(() => dialog.View.IsEnabled);

        // A place to stay, and Escape: the window is gone at once and does not come back before the page has heard of it.
        Press(dialog.GetVisualDescendants().OfType<ToggleButton>().First(one => one.IsEffectivelyVisible));
        await Until(() => page.Events.Any(item => item.Name == "value" && item.Data.GetProperty("n").GetInt32() == last + 1));
        dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await Until(() => !dialog.IsVisible && Pressed(page) == $"new cancel {last + 2}");
        await page.PostAsync("/host/native/tool", Tool(last + 1));
        await Task.Delay(100);
        Assert.Empty(Open(window));
        await AskAsync(stage);
        await page.PostAsync("/host/native/tool", Tool(last + 2));

        // One above the other; the lower one goes on when the upper one is gone.
        await AskAsync(stage, "close", "rename");
        await AskAsync(stage, "close");
        var close = Open(window).Single();
        Press(close.GetVisualDescendants().OfType<Button>().Last(button => AutomationProperties.GetName(button) == "Ohne Speichern schließen"));
        await Until(() => Pressed(page).StartsWith("close other", StringComparison.Ordinal));
        await page.PostAsync("/host/native/tool", Tool(last + 3));

        // A new page asks its own questions.
        window.Core.Editor.Theme = "light";
        stage.Browser.Crash();
        await Until(() => Open(window).Count == 0);
    });

    [Fact]
    public async Task The_service_takes_only_forms_it_understands()
    {
        await using var app = new TestApp();
        using var page = await app.StartAsync();
        var data = Fixture("de");
        foreach (var (_, one) in data)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await page.PostTextAsync("/host/native/card", one!["form"]!.ToJsonString())).StatusCode);
            Assert.All(app.Host.Forms.Card!.Fields, field => Assert.True(field.IsWhole, field.Kind + " " + field.Key));
            Assert.Equal(HttpStatusCode.NoContent, (await page.PostTextAsync("/host/native/values", one["state"]!.ToJsonString())).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await page.PostTextAsync("/host/native/counts", one["counts"]?.ToJsonString() ?? "null")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NoContent, (await page.PostTextAsync("/host/native/card", "null")).StatusCode);
        Assert.Null(app.Host.Forms.Card);
        foreach (var (part, text) in new[] { ("card", "{}"), ("card", """{"id":"f1","kind":"adjust","title":"x","icon":"sun","wide":false,"fields":[null],"buttons":[]}"""), ("values", """{"id":"f1"}"""), ("counts", """{"id":"f1","heights":{"all":[1,2]}}"""), ("dialogs", """{"dialogs":[null]}"""), ("dialogs", "null"), ("answers", """{"answers":[null]}""") })
            Assert.Equal(HttpStatusCode.BadRequest, (await page.PostTextAsync("/host/native/" + part, text)).StatusCode);

        // The dialogs with the places.
        app.Host.Browsed = [await app.Core.Files.OpenAsync(app.Put("Meer.png", Sample.Png()))];
        app.Host.Placed = app.Host.Browsed[0];
        Assert.Equal("Meer.png", (await Body(await page.PostAsync("/host/dialogs/open", new { asLayer = true, place = "p1" })))[0].GetProperty("name").GetString());
        Assert.Equal("Meer.png", (await Body(await page.PostAsync("/host/dialogs/save-as", new { name = "Meer: 1", links = true, computer = false }))).GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await page.PostAsync("/host/dialogs/link", new { id = "k3" })).StatusCode);
        Assert.Equal(["browse True p1", "place Meer- 1 True False", "share k3"], app.Host.Asked);

        static async Task<JsonElement> Body(HttpResponseMessage answer) => JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement;
    }

    private static string Pressed(TestPage page) => page.Events.Last(item => item.Name == "press").Data is var data ? $"{data.GetProperty("form").GetString()} {data.GetProperty("button").GetString()} {data.GetProperty("n").GetInt32()}" : "";
    private static T Named<T>(Visual part, string name) where T : Control => part.GetVisualDescendants().OfType<T>().Single(control => control.IsEffectivelyVisible && AutomationProperties.GetName(control) == name);

    private static void Click(Window window, Control control)
    {
        var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
    }
}
