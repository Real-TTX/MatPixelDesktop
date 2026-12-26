using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using MatDesktop;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Controls;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Pages;
using Xunit;

namespace MatPixelDesktop.Tests;

/// <summary>The whole way through the window without a screen. MATPIXEL_SHOTS = a folder for pictures of every page.</summary>
public sealed class WindowTests
{
    private static string? Shots => Environment.GetEnvironmentVariable("MATPIXEL_SHOTS") is { Length: > 0 } folder ? Directory.CreateDirectory(folder).FullName : null;

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    internal static async Task InWindowAsync(Func<Task> run)
    {
        var session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));
        Exception? wrong = null;
        // With a result, or nobody waits for the end of it.
        await session.Dispatch(async () =>
        {
            try { await run(); }
            catch (Exception exception) { wrong = exception; }
            return true;
        }, CancellationToken.None);
        // Avalonia 11.3 may make the session before it knows the task it runs in (StartNew, a race). Dispose has ended it by then and only cannot wait for that task.
        try { session.Dispose(); }
        catch (NullReferenceException) { await Task.Delay(500); }
        // Thrown out here: a session that ends with an exception may wait for ever.
        if (wrong is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(wrong);
    }

    [Theory]
    [InlineData("de", "de-AT", "de-AT"), InlineData("en", "en-US", "en-US"), InlineData("de", "en-US", "de-DE"), InlineData("en", "de-DE", "en-GB")]
    public void Times_look_as_at_the_system_while_it_has_the_language(string language, string system, string formats)
    {
        var culture = Ui.FormatsFor(language, CultureInfo.GetCultureInfo(system));
        Assert.Equal(formats, culture.Name);
        var today = Ui.When(new DateTimeOffset(DateTime.Today.AddHours(13).AddMinutes(48)), culture);
        if (formats == "en-US") Assert.Matches(@", 1:48\sPM$", today);
        else Assert.EndsWith(", 13:48", today);
    }

    [Theory]
    [InlineData("de"), InlineData("en")]
    public async Task From_the_start_page_to_the_editor_and_back(string language)
    {
        await using var app = new TestApp();
        await InWindowAsync(async () =>
        {
            App.UseLanguage(language);
            var isGerman = language == "de";
            string Say(string german, string english) => isGerman ? german : english;
            FakeBrowser.Last = null;
            Browsers.Make = options => new FakeBrowser(options);
            var core = app.Core;
            core.Settings.Update(settings => settings with { Theme = "light", Language = language });
            App.UseTheme("light");
            using var updater = new Updater(core);
            var window = new MainWindow(core, updater);
            window.Show();
            Assert.IsType<StartPage>(window.Current);
            var menu = window.GetVisualDescendants().OfType<MatNav>().Single();
            await Until(() => Tiles(window).Count == 3);
            Assert.DoesNotContain(Assert.IsType<TextBlock>(menu.VersionButton.Content).TextLayout.TextLines, line => line.HasCollapsed);
            await Shot(window, language, "1-start");
            // Nobody has needed a browser so far.
            Assert.Null(FakeBrowser.Last);

            Press(Tiles(window)[0]);
            await Until(() => window.IsEditing && FakeBrowser.Last?.Page is not null);
            var browser = FakeBrowser.Last!;
            var page = browser.Page!;
            await page.EventAsync("new");
            Assert.True(browser.Options.IsSeparate);
            Assert.False(menu.IsEffectivelyVisible);
            await browser.SayAsync("Sommer", 1);
            await Until(() => window.Title == "Sommer – MatPixel");
            Assert.Equal(1, core.Session.Pictures);
            await Shot(window, language, "2-editor");

            // The menu of the editor leads back; what is open waits.
            await page.PostAsync("/host/show", new { page = "home" });
            await Until(() => !window.IsEditing);
            Assert.True(menu.IsEffectivelyVisible);
            Assert.Equal("MatPixel", window.Title);
            var opened = menu.Items.Single(item => item.Label == Say("Offene Bilder", "Open pictures"));
            Assert.Equal(1, opened.Badge);
            opened.RaiseEvent(new(Button.ClickEvent));
            await Until(() => window.IsEditing);
            Press(Buttons(window).Single(button => AutomationProperties.GetName(button) == Say("Startseite", "Start page")));
            await Until(() => !window.IsEditing);
            Assert.Equal(1, browser.Loads);

            // A file that is there, one that is not, and what the start page shows of them.
            await window.OpenAsync([app.File("weg.png")]);
            Assert.Equal(Say("weg.png: Die Datei gibt es nicht mehr.", "weg.png: The file is no longer there."), window.Current!.Message);
            var (canoe, own) = (Path.Combine(app.Root, Say("Kanu.jpg", "Canoe.jpg")), Path.Combine(app.Root, Say("Sommerfest.matpixel", "Summer party.matpixel")));
            await File.WriteAllBytesAsync(canoe, Sample.Photo("kanu"));
            await File.WriteAllBytesAsync(own, [.. "PK"u8]);
            await window.OpenAsync([canoe, own]);
            Assert.True(window.IsEditing);
            var files = (await page.EventAsync("open")).GetProperty("files").Deserialize<PictureFile[]>(JsonSerializerOptions.Web)!;
            foreach (var file in files) await page.GetAsync($"/host/files/{file.Id}");
            await page.PutAsync($"/host/files/{files[1].Id}/preview", Sample.Preview("strand", Say("SOMMERFEST", "SUMMER PARTY")));
            var picture = Path.GetFileNameWithoutExtension(own);
            await browser.SayAsync(picture, 3, files);
            window.ShowPlace(MainWindow.Place.Start);
            await Until(() => Tiles(window).Count == 5);
            Assert.Equal([Path.GetFileName(own), Path.GetFileName(canoe)], Tiles(window).Skip(3).Select(tile => tile.TileName));
            var shared = Directory.CreateDirectory(app.Folder(Say("Urlaub", "Holiday"))).FullName;
            await File.WriteAllBytesAsync(Path.Combine(shared, Say("Mops.jpg", "Pug.jpg")), Sample.Photo("mops"));
            await File.WriteAllBytesAsync(Path.Combine(shared, Say("Mops nah.jpg", "Pug close-up.jpg")), Sample.Detail("mops"));
            await File.WriteAllBytesAsync(Path.Combine(shared, Say("Strand.jpg", "Beach.jpg")), Sample.Photo("strand"));
            core.Connect(shared);
            await Until(() => Tiles(window).Count == 8);
            await Until(() => Tiles(window).Skip(3).All(tile => tile.GetVisualDescendants().OfType<Image>().Any(image => image.Source is Bitmap)));
            // The tiles scroll up to the lower and the right edge of the window, not to a line before them.
            var start = window.Current!;
            var scrolling = start.GetVisualDescendants().OfType<ScrollViewer>().First(viewer => viewer.IsEffectivelyVisible);
            Assert.Equal(new Point(start.Bounds.Width, start.Bounds.Height), scrolling.TranslatePoint(new Point(scrolling.Bounds.Width, scrolling.Bounds.Height), start));
            // And nothing around them cuts them off before.
            foreach (var around in scrolling.GetVisualAncestors().TakeWhile(item => item != start).Where(item => item.ClipToBounds))
                Assert.Equal(new Point(start.Bounds.Width, start.Bounds.Height), around.TranslatePoint(new Point(around.Bounds.Width, around.Bounds.Height), start));
            await Shot(window, language, "3-start");
            window.ShowPlace(MainWindow.Place.Settings);
            await Until(() => Texts(window).Contains(Say("Programm", "Program")));
            await Shot(window, language, "4-settings");
            window.UseTheme("dark");
            Assert.Equal("dark", (await page.EventAsync("theme", 2)).GetProperty("theme").GetString());
            Assert.Equal(("dark", "dark"), (browser.Theme, core.Settings.Read().Theme));
            await Shot(window, language, "5-settings-dark");
            window.ShowPlace(MainWindow.Place.Start);
            await Shot(window, language, "6-start-dark");
            window.ShowPlace(MainWindow.Place.Editor);
            await Shot(window, language, "2-editor-dark");
            window.ShowPlace(MainWindow.Place.Start);
            window.UseTheme("light");

            // A connected folder that has gone says so.
            core.Connect(app.Folder("Gibt es nicht"));
            await Until(() => Texts(window).Contains(Say("Diesen Ordner gibt es nicht mehr.", "This folder is no longer there.")));

            // Taken from the list, the file stays.
            var recent = Tiles(window)[3];
            ((MenuItem)recent.MakeMenu!().Last()).RaiseEvent(new(MenuItem.ClickEvent));
            await Until(() => Tiles(window).Count == 7);
            Assert.True(File.Exists(own));

            // A page that crashes comes back, and an empty one that has just begun is no reason to leave the editor or to forget the session.
            window.ShowPlace(MainWindow.Place.Editor);
            await Until(() => window.IsEditing);
            browser.Crash();
            await Until(() => browser.Loads == 2 && browser.Page is not null);
            await browser.SayAsync("", 0);
            await Task.Delay(700);
            Assert.True(window.IsEditing);
            Assert.Equal(3, core.Session.Pictures);
            await browser.SayAsync(picture, 3, files);
            await Until(() => window.Title == $"{picture} – MatPixel");

            // The last picture is closed: the start page.
            await browser.SayAsync("", 0);
            await Until(() => !window.IsEditing);
            Assert.DoesNotContain(opened, menu.Items);
            Assert.Equal(0, core.Session.Pictures);

            // It crashes again and again: a sentence instead of a circle.
            window.ShowPlace(MainWindow.Place.Editor);
            for (var round = 0; round < 3; round++) browser.Crash();
            await Until(() => Buttons(window).Any(button => AutomationProperties.GetName(button) == Say("Noch einmal versuchen", "Try again")));
            await Shot(window, language, "7-crashed");
            Press(Buttons(window).Single(button => AutomationProperties.GetName(button) == Say("Noch einmal versuchen", "Try again")));
            await Until(() => browser.Page is not null);
            await browser.SayAsync(picture, 2);
            await Until(() => core.Session.Pictures == 2);

            window.Close();
            await Until(() => !window.IsVisible);
            Assert.Equal(2, core.Session.Pictures);
        });
    }

    /// <summary>What a menu offers is made anew each time somebody opens it, and it has to be there the first time, too.</summary>
    [Fact]
    public async Task A_menu_shows_its_entries_when_it_opens()
    {
        await using var app = new TestApp();
        await InWindowAsync(async () =>
        {
            Browsers.Make = options => new FakeBrowser(options);
            using var updater = new Updater(app.Core);
            var window = new MainWindow(app.Core, updater);
            window.Show();
            window.ShowPlace(MainWindow.Place.Connections);
            await Until(() => window.Current is ConnectionsPage);
            Button? Connect() => window.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.Flyout is not null && button.IsEffectivelyVisible);
            await Until(() => Connect() is not null);
            var connect = Connect()!;
            for (var round = 0; round < 2; round++)
            {
                connect.Flyout!.ShowAt(connect);
                await Until(() => connect.Flyout.IsOpen);
                await Task.Delay(100);
                Assert.Equal(ConnectionKind.All.Count + 1, window.GetVisualDescendants().OfType<MenuFlyoutPresenter>().Single().GetVisualDescendants().OfType<MenuItem>().Count(item => item.Bounds.Height > 0));
                connect.Flyout.Hide();
                await Until(() => !connect.Flyout.IsOpen);
            }
            window.Quit();
        });
    }

    [Fact]
    public async Task What_was_open_is_there_again_and_the_tray_only_when_somebody_wants_it()
    {
        await using var app = new TestApp();
        await InWindowAsync(async () =>
        {
            App.UseLanguage("de");
            FakeBrowser.Last = null;
            Browsers.Make = options => new FakeBrowser(options);
            var core = app.Core;
            core.Session = new EditorState { Name = "Sommer", Pictures = 1, Unsaved = 1 };
            core.Settings.Update(settings => settings with { MinimizesToTray = true });
            using var updater = new Updater(core);
            var window = new MainWindow(core, updater);
            var isClosed = false;
            window.Closed += (_, _) => isClosed = true;
            window.Show();
            Assert.True(window.IsEditing);
            await Until(() => FakeBrowser.Last?.Page is not null);
            var browser = FakeBrowser.Last!;
            await browser.SayAsync("Sommer", 1);

            window.Close();
            await Until(() => !window.IsVisible);
            await Task.Delay(300);
            Assert.False(isClosed);
            Assert.DoesNotContain(browser.Page!.Events, item => item.Name == "close");
            window.Show();
            Assert.True(window.IsEditing);

            // An editor that has hung up does not keep MatPixel open.
            browser.Answers = false;
            MainWindow.CloseTime = TimeSpan.FromSeconds(1);
            window.Quit();
            await Until(() => isClosed);
        });
    }

    [Theory]
    [InlineData(false), InlineData(true)]
    public async Task Windows_logs_off_whether_the_window_is_there_or_in_the_tray(bool isInTray)
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var app = new TestApp();
        await InWindowAsync(async () =>
        {
            FakeBrowser.Last = null;
            Browsers.Make = options => new FakeBrowser(options);
            var core = app.Core;
            core.Session = new EditorState { Name = "Sommer", Pictures = 1, Unsaved = 1 };
            core.Settings.Update(settings => settings with { MinimizesToTray = isInTray });
            using var updater = new Updater(core);
            var window = new MainWindow(core, updater);
            var isClosed = false;
            window.Closed += (_, _) => isClosed = true;
            window.Show();
            await Until(() => FakeBrowser.Last?.Page is not null);
            var page = FakeBrowser.Last!.Page!;
            if (isInTray)
            {
                window.Close();
                await Until(() => !window.IsVisible);
                Assert.False(isClosed);
            }
            LogOff(window);
            // At once, and the editor could store what is open before.
            Assert.True(isClosed);
            Assert.Contains(page.Events, item => item.Name == "close");
        });
    }

    /// <summary>What Avalonia does with every window when Windows logs off.</summary>
    private static void LogOff(Window window) => typeof(Window).GetMethod("CloseCore", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(window, [WindowCloseReason.ApplicationShutdown, false, false]);

    [Fact]
    public Task The_setup_asks_what_installer_json_offers() => OperatingSystem.IsWindows() ? SetupAsync() : Task.CompletedTask;

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static async Task SetupAsync()
    {
        await InWindowAsync(async () =>
        {
            App.UseLanguage("de");
            App.UseTheme("light");
            IReadOnlyDictionary<string, bool>? chosen = null;
            var window = Setup.SetupWindow.Create(MatSetupMode.Setup, @"C:\Users\Anna\AppData\Local\Programs\MatPixel", null, run => { chosen = run.Options; return Task.CompletedTask; });
            window.Show();
            await Shot(window, "de", "8-setup");
            window.GoTo(MatSetupStepKind.Options);
            await Shot(window, "de", "9-setup-options");
            Assert.Equal(InstallChoices.Defaults, Setup.SetupWindow.ChoicesOf(window.OptionValues));
            await window.RunAsync();
            Assert.NotNull(chosen);
            Assert.True(window.Succeeded);
            window.Close();
        });
    }

    internal static IReadOnlyList<Button> Buttons(Window window) => [.. window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible)];
    internal static IReadOnlyList<Tile> Tiles(Window window) => [.. window.GetVisualDescendants().OfType<Tile>().Where(tile => tile.IsEffectivelyVisible)];
    internal static IReadOnlyList<string> Texts(Visual part) => [.. part.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).Select(text => text.Text ?? "")];
    internal static void Press(Button button) => button.RaiseEvent(new(Button.ClickEvent));

    internal static async Task Until(Func<bool> isSo, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(isSo))] string what = "")
    {
        for (var round = 0; round < 300; round++)
        {
            if (isSo()) return;
            await Task.Delay(30);
        }
        throw new TimeoutException(what);
    }

    internal static async Task Shot(Window window, string language, string name)
    {
        if (Shots is not { } folder) return;
        await Task.Delay(400);
        // Held until it is written: a bitmap nobody holds may be collected while Skia still reads it.
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(folder, $"{name}-{language}.png"));
    }
}
