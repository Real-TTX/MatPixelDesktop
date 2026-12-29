using System.Net;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using MatDesktop;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Controls;
using MatPixelDesktop.Core.Models;
using Xunit;
using static MatPixelDesktop.Tests.WindowTests;

namespace MatPixelDesktop.Tests;

/// <summary>The head of the editor: what the page says of it, what the window draws, and what goes back.</summary>
public sealed class HeadTests
{
    /// <summary>The menus as the editor sends them (fixtures, taken from the real one).</summary>
    private static string Menus(string language) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", $"menus-{language}.json"));

    private static readonly string[] OffWithOneLayer = ["give", "share", "undo", "redo", "deselect", "feather", "toLayer", "cropSelection", "flatten", "mergeLayer", "removeLayer", "ungroup", "toPixels", "layerUp", "layerDown", "removeMask", "invertMask", "switchMask"];

    private static object State(object[] pictures, string? active, string[]? off = null, string[]? on = null, object? main = null, string saving = "saved", string text = "", string? typing = null) => new
    {
        off = off ?? OffWithOneLayer, on = on ?? [], marks = new[] { "lockLayer", "switchMask" }, pictures, active, saving, text, typing,
        main = main ?? new { id = "export", text = MatLanguage.IsGerman ? "Exportieren" : "Export", hint = "Strg+E" }
    };

    private static object Picture(string id, string name, bool unsaved = false) => new { id, name, unsaved };

    [Theory]
    [InlineData("de"), InlineData("en")]
    public async Task The_window_draws_what_the_editor_says(string language)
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
            await window.NewAsync();
            await Until(() => FakeBrowser.Last?.Page is not null);
            var (browser, page) = (FakeBrowser.Last!, FakeBrowser.Last!.Page!);
            var head = window.GetVisualDescendants().OfType<EditorHead>().Single();
            Assert.False(head.IsReady);
            Assert.Contains(Say("Editor startet …", "Editor is starting …"), Texts(window));
            await Shot(window, language, "10-head-starts");

            // Everything an entry names is there, with its icon.
            await page.PostTextAsync("/host/native/menus", Menus(language));
            string[] small = ["strand", "kanu", "mops"];
            object[] pictures = [Picture("a", Say("Strand", "Beach")), Picture("b", Say("Kanu", "Canoe"), true), Picture("c", Say("Mops", "Pug"), true)];
            await page.PostAsync("/host/native/head", State(pictures, "c"));
            foreach (var (id, name) in new[] { "a", "b", "c" }.Zip(small)) await page.PutAsync("/host/native/pictures/" + id, Sample.Preview(name, ""));
            await browser.SayAsync(Say("Mops", "Pug"), 3);
            await Until(() => head.IsReady && TilesOf(window).Count == 3 && Texts(window).Contains(Say("Mops", "Pug")));
            // On a Mac they are in the menu bar of the system.
            var menu = head.GetVisualDescendants().OfType<Menu>().SingleOrDefault();
            Assert.Equal(OperatingSystem.IsMacOS(), menu is null);
            var tops = menu?.Items.OfType<MenuItem>().ToList() ?? [];
            Assert.Equal(menu is null ? 0 : 8, tops.Count);
            Assert.All(tops.SelectMany(top => top.Items.OfType<MenuItem>()), entry => Assert.NotNull(MatIcon.Find(((MatIcon)entry.Icon!).Icon!)));
            Assert.All(tops, top => Assert.IsNotType<Separator>(top.Items[^1]));
            if (menu is not null)
            {
                Assert.Equal(language == "de" ? "DBAIEPFS" : "FESILATV", string.Concat(tops.Select(top => top.Tag)));
                Assert.False(Entry(tops, "undo").IsEnabled);
                Assert.True(Entry(tops, "imageSize").IsEnabled);
            }
            Assert.Contains(Say("Mops", "Pug"), Texts(window));
            Assert.DoesNotContain(Say("Kanu", "Canoe"), Texts(window));
            Assert.False(window.GetVisualDescendants().OfType<MatNav>().Single().IsEffectivelyVisible);
            await Shot(window, language, "11-head");

            // What somebody chooses goes to the editor, and the keys with it.
            if (menu is not null)
            {
                head.OpenMenu('I');
                await Until(() => head.IsOpen && tops[3].IsSubMenuOpen);
                await Shot(window, language, "12-head-menu");
                var focused = browser.Focused;
                Entry(tops, "imageSize").RaiseEvent(new(MenuItem.ClickEvent));
                menu.Close();
                await Until(() => browser.Focused > focused);
            }
            else app.Core.Editor.Run("imageSize");
            Assert.Equal("imageSize", (await page.EventAsync("run")).GetProperty("id").GetString());
            Press(TilesOf(window)[0]);
            var chosen = await page.EventAsync("picture");
            Assert.Equal(("a", false), (chosen.GetProperty("id").GetString(), chosen.GetProperty("close").GetBoolean()));
            Press(TilesOf(window)[2].GetVisualDescendants().OfType<Button>().Single());
            chosen = await page.EventAsync("picture", 2);
            Assert.Equal(("c", true), (chosen.GetProperty("id").GetString(), chosen.GetProperty("close").GetBoolean()));
            Press(Named(window, Say("Exportieren", "Export")));
            Assert.Equal("export", (await page.EventAsync("run", 2)).GetProperty("id").GetString());
            // A key the window gets: the page would have understood it.
            window.KeyPress(Key.Z, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control, PhysicalKey.Z, "z");
            Assert.Equal("undo", (await page.EventAsync("run", 3)).GetProperty("id").GetString());

            // A tick, a photo of another app, a question of the page, and what went wrong.
            await page.PostAsync("/host/native/head", State(pictures, "a", off: [], on: ["lockLayer"], main: new { id = "give", text = Say("Zurück an MatPhoto", "Back to MatPhoto"), hint = Say("Zurück an MatPhoto: Sommer", "Back to MatPhoto: Summer") }, saving: "failed", text: Say("Nicht gesichert", "Not kept"), typing: "dialog"));
            await Until(() => !head.IsReady);
            if (menu is not null) Assert.Equal("check", ((MatIcon)Entry(tops, "lockLayer").Icon!).Icon);
            Assert.Contains(Say("Zurück an MatPhoto", "Back to MatPhoto"), Texts(window));
            Assert.False(head.HasMenu(null));
            await Shot(window, language, "13-head-question");

            window.UseTheme("dark");
            await page.PostAsync("/host/native/head", State(pictures, "c"));
            await Until(() => head.IsReady);
            window.Width = window.MinWidth;
            await Task.Delay(100);
            var last = head.Children[^1];
            Assert.True(last.TranslatePoint(new Point(last.Bounds.Width, 0), window)!.Value.X <= window.MinWidth - (OperatingSystem.IsMacOS() ? 0 : 138), "nothing lies under the buttons of the window");
            await Shot(window, language, "14-head-narrow-dark");
            window.Width = 1360;
            await Shot(window, language, "15-head-dark");

            // A page that crashes knows nothing until it speaks again, and the start page has its own title bar.
            browser.Crash();
            Assert.False(head.IsReady);
            Press(Named(window, Say("Startseite", "Start page")));
            Assert.False(window.IsEditing);
            Assert.False(head.IsEffectivelyVisible);
            window.UseTheme("light");
            window.Quit();
            await Until(() => !window.IsVisible);
        });
    }

    [Fact]
    public async Task The_menu_bar_of_a_Mac_has_the_same_menus()
    {
        await using var app = new TestApp();
        await InWindowAsync(() =>
        {
            App.UseLanguage("de");
            var (isEditing, chosen, sent) = (true, new List<string>(), new List<string>());
            var window = new Window();
            MenuBar.SendToField = sent.Add;
            var bar = new MenuBar(window, () => isEditing, chosen.Add);
            bar.Arrange();
            Assert.Equal(["Bearbeiten"], Heads());
            bar.Show(JsonSerializer.Deserialize<HeadMenus>(Menus("de"), JsonSerializerOptions.Web)!);
            Assert.Equal(["Datei", "Bearbeiten", "Auswahl", "Bild", "Ebene", "Anpassungen", "Filter", "Ansicht"], Heads());
            var (undo, copy, delete, size, panels) = (Item("Rückgängig"), Item("Kopieren"), Item("Inhalt löschen"), Item("Bildgröße …"), Item("Leisten ausblenden"));
            Assert.False(undo.IsEnabled);
            bar.Show(JsonSerializer.SerializeToElement(State([Picture("a", "Strand")], "a", off: ["cut"], on: ["lockLayer"])).Deserialize<HeadState>(JsonSerializerOptions.Web)!);
            // Keys a field needs are never taken from it.
            Assert.Equal((new KeyGesture(Key.Z, OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control), null, null), (undo.Gesture, delete.Gesture, panels.Gesture));
            Assert.True(Item("Sperren").IsChecked);
            bar.Choose("undo");
            bar.Choose("imageSize");
            Assert.Equal(["undo", "imageSize"], chosen);
            // Somebody writes: copying means the text, the rest the picture.
            bar.Show(JsonSerializer.SerializeToElement(State([Picture("a", "Strand")], "a", off: ["copy"], typing: "field")).Deserialize<HeadState>(JsonSerializerOptions.Web)!);
            Assert.True(copy.IsEnabled);
            bar.Choose("copy");
            Assert.Equal(["copy:"], sent);
            bar.Show(JsonSerializer.SerializeToElement(State([Picture("a", "Strand")], "a", off: [], typing: "dialog")).Deserialize<HeadState>(JsonSerializerOptions.Web)!);
            Assert.Equal((true, false), (copy.IsEnabled, size.IsEnabled));
            // In a field of the window copying is its own matter: neither the page nor the picture hears of it.
            bar.Show(JsonSerializer.SerializeToElement(State([Picture("a", "Strand")], "a", off: ["copy", "undo"])).Deserialize<HeadState>(JsonSerializerOptions.Web)!);
            Assert.False(copy.IsEnabled);
            bar.IsTyping = true;
            Assert.True(copy.IsEnabled && undo.IsEnabled);
            bar.Choose("copy");
            Assert.Equal((1, 2), (sent.Count, chosen.Count));
            bar.IsTyping = false;
            Assert.False(copy.IsEnabled);
            isEditing = false;
            bar.Arrange();
            Assert.Equal(["Bearbeiten"], Heads());
            return Task.CompletedTask;

            IEnumerable<string?> Heads() => NativeMenu.GetMenu(window)!.Items.OfType<NativeMenuItem>().Select(item => item.Header);
            NativeMenuItem Item(string text) => NativeMenu.GetMenu(window)!.Items.OfType<NativeMenuItem>().SelectMany(item => item.Menu!.Items).OfType<NativeMenuItem>().Single(item => item.Header == text);
        });
    }

    [Fact]
    public async Task The_service_takes_only_what_it_understands()
    {
        await using var app = new TestApp();
        using var page = await app.StartAsync();
        await page.PostTextAsync("/host/native/menus", Menus("en"));
        Assert.Equal(8, app.Host.Menus!.Menus.Count);
        Assert.Equal("undo", app.Host.Menus.Keys["ctrl+z"]);
        await page.PostAsync("/host/native/head", State([Picture("a", "Beach", true)], "a"));
        Assert.Equal(("a", true, "export"), (app.Host.Head!.Active, app.Host.Head.Pictures[0].Unsaved, app.Host.Head.Main.Id));
        var png = Sample.Png();
        await page.PutAsync("/host/native/pictures/a", png);
        Assert.Equal(png, app.Host.Small["a"]);
        foreach (var (path, text) in new[] { ("menus", "{}"), ("menus", "{ \"menus\": [null], \"keys\": {} }"), ("menus", "{ \"menus\": [{ \"id\": \"a\", \"text\": \"A\", \"items\": [null] }], \"keys\": {} }"), ("head", "null"), ("head", "{ \"off\": [], \"pictures\": null }"), ("head", "nothing") })
            Assert.Equal(HttpStatusCode.BadRequest, (await page.PostTextAsync("/host/native/" + path, text)).StatusCode);

        // A click counts for the page that is there, not for one that comes later.
        app.Core.Editor.Run("addLayer");
        await page.ListenAsync();
        app.Core.Editor.Run("undo");
        app.Core.Editor.ClosePicture("a");
        Assert.Equal("undo", (await page.EventAsync("run")).GetProperty("id").GetString());
        Assert.True((await page.EventAsync("picture")).GetProperty("close").GetBoolean());
    }

    private static List<HeadTile> TilesOf(Window window) => [.. window.GetVisualDescendants().OfType<HeadTile>().Where(tile => tile.IsEffectivelyVisible)];
    private static Button Named(Window window, string name) => Buttons(window).Single(button => AutomationProperties.GetName(button) == name);

    private static MenuItem Entry(List<MenuItem> tops, string id)
    {
        var text = JsonSerializer.Deserialize<HeadMenus>(Menus(MatLanguage.Code), JsonSerializerOptions.Web)!.Menus.SelectMany(menu => menu.Items).Single(item => item.Id == id).Text;
        return tops.SelectMany(top => top.Items.OfType<MenuItem>()).First(entry => AutomationProperties.GetName(entry) == text);
    }
}
