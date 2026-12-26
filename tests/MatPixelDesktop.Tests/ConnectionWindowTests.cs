using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using MatDesktop;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Pages;
using Xunit;
using static MatPixelDesktop.Tests.WindowTests;

namespace MatPixelDesktop.Tests;

/// <summary>The page "Verbindungen": connecting with the code, how a connection stands, connecting it again, taking it away.</summary>
public sealed class ConnectionWindowTests
{
    private static void Press(Window window, string name) => WindowTests.Press(Buttons(window).First(button => (AutomationProperties.GetName(button) ?? button.Content as string) == name));
    private static IReadOnlyList<string> Pills(Window window) => [.. window.GetVisualDescendants().OfType<MatStatePill>().Where(pill => pill.IsEffectivelyVisible).Select(pill => pill.Text)];

    [Theory]
    [InlineData("de"), InlineData("en")]
    public async Task MatCloud_and_MatPhoto_are_on_the_start_page(string language)
    {
        await using var app = new TestApp();
        await using var cloud = new FakeCloud();
        await using var photos = new FakePhoto();
        await using var server = new FakePixel();
        var before = Ui.OpenExternal;
        await InWindowAsync(async () =>
        {
            Ui.OpenExternal = _ => { };
            App.UseLanguage(language);
            string Say(string german, string english) => language == "de" ? german : english;
            FakeBrowser.Last = null;
            Browsers.Make = options => new FakeBrowser(options);
            var core = app.Core;
            App.UseTheme("light");
            using var updater = new Updater(core);
            var window = new MainWindow(core, updater);
            window.Show();
            window.ShowConnect(ConnectionKind.Cloud);
            var page = Assert.IsType<ConnectPage>(window.Current);
            Assert.Equal("https://matcloud.info", page.Address);
            await Shot(window, language, "30-connect-cloud");
            page.Address = cloud.Address.ToString();
            page.Connect();
            await Until(() => window.Current is ConnectionsPage);
            window.ShowConnect(ConnectionKind.Photo);
            page = Assert.IsType<ConnectPage>(window.Current);
            await Shot(window, language, "31-connect-photo");
            page.Address = photos.Address.ToString();
            page.Connect();
            await Until(() => window.Current is ConnectionsPage && core.Connections.All.Count == 2);
            // There is one MatCloud, and any number of the others.
            var list = Assert.IsType<ConnectionsPage>(window.Current);
            Assert.Equal(["Server", "MatPhoto", Say("NAS oder Ordner", "NAS or folder")], list.Choices().OfType<MenuItem>().Select(item => item.Header));
            // Connected on another computer: here it waits for the sign-in.
            cloud.Put("connections", Core.Places.PlaceAddress.IdOf("server", "https://pixel.example.com"), """{"kind":"server","address":"https://pixel.example.com","name":"pixel.example.com"}""", DateTimeOffset.UtcNow);
            await Until(() => Pills(window).Contains(Say("Neu verbinden", "Connect again")));
            list.Say(null);
            await Shot(window, language, "32-connections-all");

            window.ShowPlace(MainWindow.Place.Start);
            await Until(() => Tiles(window).Count == 6);
            Assert.Equal(["MatCloud", photos.Name, "pixel.example.com"], Tiles(window).Skip(3).Select(tile => tile.TileName));
            await Until(() => Texts(window).Contains("lena@example.com") && Texts(window).Contains("Lena"));
            await Shot(window, language, "33-start-with-places");
            window.UseTheme("dark");
            await Shot(window, language, "33-start-with-places-dark");
            window.UseTheme("light");
            WindowTests.Press(Tiles(window)[5]);
            Assert.IsType<ConnectPage>(window.Current);
            window.ShowPlace(MainWindow.Place.Start);
            WindowTests.Press(Tiles(window)[4]);
            await Until(() => window.IsEditing && FakeBrowser.Last?.Page is not null);
            Assert.Equal(core.Connections.All[1].Connection.Id, (await FakeBrowser.Last!.Page!.EventAsync("browse")).GetProperty("place").GetString());
            window.Quit();
            await Until(() => !window.IsVisible);
        });
        Ui.OpenExternal = before;
    }

    [Theory]
    [InlineData("de"), InlineData("en")]
    public async Task A_server_and_a_folder_from_the_first_to_the_last_step(string language)
    {
        await using var app = new TestApp();
        await using var server = new FakePixel { IsAllowed = null };
        var before = Ui.OpenExternal;
        await InWindowAsync(async () =>
        {
            var opened = new List<string>();
            Ui.OpenExternal = opened.Add;
            App.UseLanguage(language);
            string Say(string german, string english) => language == "de" ? german : english;
            FakeBrowser.Last = null;
            Browsers.Make = options => new FakeBrowser(options);
            var core = app.Core;
            App.UseTheme("light");
            using var updater = new Updater(core);
            var window = new MainWindow(core, updater);
            window.Show();
            window.ShowPlace(MainWindow.Place.Connections);
            var list = Assert.IsType<ConnectionsPage>(window.Current);
            await Until(() => Texts(window).Contains(Say("Noch nichts verbunden", "Nothing is connected yet")));
            await Shot(window, language, "20-connections-empty");
            Assert.Equal([.. ConnectionKind.All.Select(ConnectionsPage.NameOf), Say("NAS oder Ordner", "NAS or folder")], list.Choices().OfType<MenuItem>().Select(item => item.Header));

            ((MenuItem)list.Choices().First()).RaiseEvent(new(MenuItem.ClickEvent));
            var page = Assert.IsType<ConnectPage>(window.Current);
            await Shot(window, language, "21-connect");
            page.Address = "http://pixel.example.com";
            page.Connect();
            Assert.Equal(Say("Diese Adresse braucht https.", "This address needs https."), page.Error);
            page.Address = server.Address.ToString();
            page.Connect();
            Assert.Null(page.Error);
            await Until(() => window.GetVisualDescendants().OfType<SelectableTextBlock>().Any(text => text.Text == "WXYZ-1234"));
            await Until(() => opened.Count == 1);
            Assert.Equal(new Uri(server.Address, "/Account/Devices?code=WXYZ-1234").ToString(), opened[0]);
            await Shot(window, language, "22-connect-code");

            // Cancelled, begun again, allowed.
            Press(window, Say("Abbrechen", "Cancel"));
            await Until(() => Buttons(window).Any(button => AutomationProperties.GetName(button) == Say("Verbinden", "Connect")));
            Assert.Empty(core.Connections.All);
            server.IsAllowed = true;
            Press(window, Say("Verbinden", "Connect"));
            await Until(() => window.Current == list);
            Assert.Equal(Say($"{server.Name} ist verbunden.", $"{server.Name} is connected."), list.Message);
            await Until(() => Texts(window).Contains("lena@example.com"));
            Assert.Equal([Say("Verbunden", "Connected")], Pills(window));

            var folder = Directory.CreateDirectory(app.Folder(Say("Urlaub", "Holiday"))).FullName;
            core.Connect(folder);
            core.Connect(app.Folder("Weg"));
            await Until(() => Pills(window).SequenceEqual([Say("Verbunden", "Connected"), Say("Verbunden", "Connected"), Say("Nicht mehr da", "No longer there")]));
            list.Say(null);
            await Shot(window, language, "23-connections");
            window.UseTheme("dark");
            await Shot(window, language, "23-connections-dark");
            window.UseTheme("light");

            // Away, and there again.
            server.IsAway = true;
            Press(window, Say("Prüfen", "Check"));
            await Until(() => Pills(window).FirstOrDefault() == Say("Nicht erreichbar", "Not reachable"));
            await Until(() => list.Message == Say($"{server.Name} ist gerade nicht erreichbar.", $"{server.Name} cannot be reached right now."));
            server.IsAway = false;
            Press(window, Say("Prüfen", "Check"));
            await Until(() => list.Message == Say($"{server.Name} ist verbunden.", $"{server.Name} is connected."));

            // Somebody has ended this computer at the server: connecting again asks for nothing but the browser.
            server.EndDevices();
            Press(window, Say("Prüfen", "Check"));
            await Until(() => Pills(window).FirstOrDefault() == Say("Neu verbinden", "Connect again"));
            await Until(() => list.Message == Say($"Verbinde {server.Name} neu.", $"Connect {server.Name} again."));
            await Shot(window, language, "24-connect-again");
            Press(window, Say("Neu verbinden", "Connect again"));
            Assert.IsType<ConnectPage>(window.Current);
            await Until(() => window.Current == list);
            Assert.Equal((3, 1), (opened.Count, server.Connected));

            // A picture of the server on the start page.
            var picture = server.Add("Sommerfest.matpixel", small: Sample.Preview("strand", Say("SOMMERFEST", "SUMMER PARTY")));
            var id = core.Connections.All[0].Connection.Id;
            var file = (await core.Files.OpenAsync(id, [picture.Key], default)).Single();
            await core.Files.ReadAsync(file.Id, _ => Stream.Null, default);
            window.ShowPlace(MainWindow.Place.Start);
            await Until(() => Tiles(window).Any(tile => tile.TileName == "Sommerfest.matpixel"));
            await Until(() => Tiles(window)[3].GetVisualDescendants().OfType<Image>().Any(image => image.IsVisible));
            Assert.Contains(Texts(window), text => text.EndsWith(" · " + server.Name, StringComparison.Ordinal));
            await Shot(window, language, "25-start-with-server");
            WindowTests.Press(Tiles(window)[3]);
            await Until(() => window.IsEditing && FakeBrowser.Last?.Page is not null);
            Assert.Equal(file.Id, (await FakeBrowser.Last!.Page!.EventAsync("open")).GetProperty("files")[0].GetProperty("id").GetString());

            // The editor's own menu goes to a place through the program.
            _ = window.BrowseAsync(id);
            Assert.Equal(id, (await FakeBrowser.Last!.Page!.EventAsync("browse")).GetProperty("place").GetString());

            // Taken away after a question; the folders stay.
            window.ShowPlace(MainWindow.Place.Connections);
            Press(window, Say("Trennen", "Disconnect"));
            await Until(() => window.OwnedWindows.Count == 1);
            await Shot(window.OwnedWindows[0], language, "26-disconnect");
            Press(window.OwnedWindows[0], Say("Trennen", "Disconnect"));
            await Until(() => core.Connections.All.Count == 0 && server.Connected == 0);
            await Until(() => Pills(window).Count == 2);
            Press(window, Say("Trennen", "Disconnect"));
            await Until(() => core.Folders.Count == 1);
            window.ShowPlace(MainWindow.Place.Start);
            Assert.DoesNotContain(Tiles(window), tile => tile.TileName == "Sommerfest.matpixel");

            window.Quit();
            await Until(() => !window.IsVisible);
        });
        Ui.OpenExternal = before;
    }
}
