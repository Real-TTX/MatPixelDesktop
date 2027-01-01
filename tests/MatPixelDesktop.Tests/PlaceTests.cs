using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Places;
using MatPixelDesktop.Core.Storage;
using Xunit;

namespace MatPixelDesktop.Tests;

/// <summary>The places of docs/HOST.md of MatPixel: what the page sees of the connections of the program.</summary>
public sealed class PlaceTests
{
    internal static async Task<JsonElement> JsonOf(HttpResponseMessage answer)
    {
        Assert.True(answer.IsSuccessStatusCode, $"{(int)answer.StatusCode} {await answer.Content.ReadAsStringAsync()}");
        return await answer.Content.ReadFromJsonAsync<JsonElement>();
    }

    internal static async Task<PictureFile> FileOf(HttpResponseMessage answer) => (await JsonOf(answer)).Deserialize<PictureFile>(JsonSerializerOptions.Web)!;

    [Fact]
    public async Task A_server_is_connected_in_the_browser_and_its_key_stays_a_secret()
    {
        await using var server = new FakePixel();
        await using var app = new TestApp();
        var core = app.Core;
        List<string> told = [];
        var changes = 0;
        core.Connections.Changed += () => changes++;
        var connection = await core.ConnectAsync(server, told.Add);

        Assert.Equal(["show WXYZ-1234", $"open {server.Address}Account/Devices?code=WXYZ-1234"], told);
        Assert.Equal("matpixel-desktop", server.Client);
        Assert.StartsWith("MatPixel · ", server.Device);
        var status = Assert.Single(core.Connections.All);
        Assert.Equal((connection.Id, "server", server.Name, "ok", "lena@example.com"), (status.Connection.Id, status.Connection.Kind, status.Name, status.State, status.Connection.Account));
        Assert.Equal(new PlaceAbility(Saves: true, Folders: false, Search: true, Links: true), status.Ability);
        Assert.Equal(1, changes);
        Assert.DoesNotContain("mdk_", File.ReadAllText(Path.Combine(core.Paths.DataFolder, "connections.json")));
        Assert.DoesNotContain("mdk_", string.Concat(Directory.Exists(core.Paths.LogFolder) ? Directory.GetFiles(core.Paths.LogFolder).Select(ReadShared) : []));

        // The same server again: a new key, the same connection.
        Assert.Equal(connection.Id, (await core.ConnectAsync(server)).Id);
        Assert.Single(core.Connections.All);

        // The next start knows it.
        await app.EndAsync();
        await using var next = new TestApp(app.Root, app.Tokens);
        await next.Core.Connections.CheckAsync(connection.Id);

        var before = server.Connected;
        await next.Core.Connections.DisconnectAsync(connection.Id);
        Assert.Empty(next.Core.Connections.All);
        Assert.Equal(before - 1, server.Connected);
        Assert.Null(app.Tokens.Read(connection.Id, connection.Key));
    }

    private static string ReadShared(string file)
    {
        using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }

    [Fact]
    public async Task What_cannot_be_connected_has_a_sentence()
    {
        await using var server = new FakePixel();
        await using var app = new TestApp();
        async Task<string> Refused(string typed) => (await Assert.ThrowsAsync<ConnectException>(() => app.Core.Connections.ConnectAsync("server", typed, _ => { }, _ => { }, default))).Message;

        CoreLanguageTests.InGerman(out var back);
        using (back)
        {
            Assert.Equal("Gib die Adresse ein.", await Refused(" "));
            Assert.Equal("Das ist keine Adresse.", await Refused("ftp://pixel.example.com"));
            Assert.Equal("Diese Adresse braucht https.", await Refused("http://pixel.example.com"));
            server.IsAllowed = false;
            Assert.Equal("Der Computer wurde im Browser abgelehnt.", await Refused(server.Address.ToString()));
            server.IsAllowed = true;
            server.Product = "MatCan";
            Assert.Equal("Unter dieser Adresse antwortet kein MatPixel.", await Refused(server.Address.ToString()));
            // The key nobody uses is given back.
            Assert.Equal(0, server.Connected);
            server.IsAway = true;
            Assert.Equal($"{server.Name} ist gerade nicht erreichbar.", await Refused(server.Address.ToString()));
        }
        Assert.Empty(app.Core.Connections.All);

        // Cancelled while the person thinks.
        (server.IsAway, server.IsAllowed) = (false, null);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.Core.Connections.ConnectAsync("server", server.Address.ToString(), _ => { }, _ => cancel.CancelAfter(200), cancel.Token));
        Assert.Equal("https://pixel.example.com", PlaceAddress.Parse(" pixel.example.com/Pictures/Edit/abc ").GetLeftPart(UriPartial.Authority));
    }

    [Fact]
    public async Task The_page_opens_and_saves_at_a_server()
    {
        await using var server = new FakePixel();
        await using var app = new TestApp();
        var id = (await app.Core.ConnectAsync(server)).Id;
        var (summer, winter) = (server.Add("Sommer.matpixel", [1, 2, 3], Sample.Png()), server.Add("Winter.matpixel"));
        using var page = await app.StartAsync();
        await page.ListenAsync();

        var places = await JsonOf(await page.GetAsync("/host/places"));
        Assert.Equal($$"""{"places":[{"id":"{{id}}","kind":"server","name":"{{server.Name}}","state":"ok","saves":true,"folders":false,"search":true,"links":true}]}""", places.ToString());

        var list = await JsonOf(await page.GetAsync($"/host/places/{id}/items?limit=1"));
        Assert.Equal((2, 0), (list.GetProperty("total").GetInt32(), list.GetProperty("way").GetArrayLength()));
        var item = list.GetProperty("items")[0];
        Assert.Equal(("file", summer.Key, "Sommer.matpixel", 3, "s1"), (item.GetProperty("kind").GetString(), item.GetProperty("key").GetString(), item.GetProperty("name").GetString(), item.GetProperty("size").GetInt32(), item.GetProperty("picture").GetString()));
        Assert.EndsWith("Z", item.GetProperty("changed").GetString());
        var searched = (await JsonOf(await page.GetAsync($"/host/places/{id}/items?q=win"))).GetProperty("items");
        Assert.Equal(winter.Key, Assert.Single(searched.EnumerateArray()).GetProperty("key").GetString());
        Assert.Equal(JsonValueKind.Null, searched[0].GetProperty("picture").ValueKind);

        // An <img> has no header, but the cookie with the key.
        var picture = await page.SendAsync(HttpMethod.Get, $"/host/places/{id}/pictures/{summer.Key}?v=s1", change: request => request.Headers.Remove("X-MatPixel"));
        Assert.Equal((HttpStatusCode.OK, "image/png", true), (picture.StatusCode, picture.Content.Headers.ContentType!.MediaType, picture.Headers.CacheControl!.MaxAge > TimeSpan.FromDays(30)));
        Assert.Equal(HttpStatusCode.Forbidden, (await page.SendAsync(HttpMethod.Get, $"/host/places/{id}/items", change: request => request.Headers.Remove("X-MatPixel"))).StatusCode);
        using (var stranger = new HttpClient()) Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync($"{page.Origin}/host/places/{id}/pictures/{summer.Key}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await page.GetAsync($"/host/places/{id}/pictures/{winter.Key}")).StatusCode);

        // Open, read, save.
        var file = Assert.Single((await JsonOf(await page.PostAsync($"/host/places/{id}/open", new { keys = new[] { summer.Key } }))).Deserialize<List<PictureFile>>(JsonSerializerOptions.Web)!);
        server.AnswersWithList = true;
        Assert.Equal(file.Id, (await JsonOf(await page.PostAsync($"/host/places/{id}/open", new { keys = new[] { summer.Key } })))[0].GetProperty("id").GetString());
        Assert.Matches("^k[a-z2-7]{15}$", file.Id);
        Assert.Equal(("Sommer.matpixel", "Meine Bilder", "v1", 3), (file.Name, file.Folder, file.Stamp, file.Size));
        // The address is the one the person has connected, whatever the server calls itself.
        Assert.Equal(new FilePlace(id, "server", server.Name, $"{server.Address}Pictures/Edit/{summer.Key}"), file.Place);
        var read = await page.GetAsync($"/host/files/{file.Id}");
        Assert.Equal(("v1", "Sommer.matpixel", 3L), (read.Headers.GetValues("X-Stamp").Single(), read.Headers.GetValues("X-Name").Single(), read.Content.Headers.ContentLength));
        Assert.Equal([1, 2, 3], await read.Content.ReadAsByteArrayAsync());
        file = await FileOf(await page.PutAsync($"/host/files/{file.Id}", [4, 5], file.Stamp));
        Assert.Equal(("v2", 2), (file.Stamp, file.Size));
        Assert.Equal([4, 5], summer.Content);
        Assert.Equal(HttpStatusCode.NoContent, (await page.PutAsync($"/host/files/{file.Id}/preview", Sample.Png(20, 20))).StatusCode);
        Assert.Equal(Sample.Png(20, 20), summer.Small);

        // Somebody else has saved.
        (summer.Content, summer.Version) = ([9], 7);
        var refused = await page.PutAsync($"/host/files/{file.Id}", [6], file.Stamp);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var told = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("changed", "v7"), (told.GetProperty("error").GetString(), told.GetProperty("file").GetProperty("stamp").GetString()));
        Assert.Equal([9], summer.Content);
        Assert.Equal("v8", (await FileOf(await page.PutAsync($"/host/files/{file.Id}", [6], "*"))).Stamp);

        // The name is still good after a restart, and the start page knows the file.
        await app.EndAsync();
        await using var next = new TestApp(app.Root, app.Tokens);
        Assert.Equal("v8", (await next.Core.Files.DescribeAsync(file.Id)).Stamp);
        Assert.Equal((file.Id, "Sommer.matpixel"), (Assert.Single(next.Core.Files.Recent(5)).Id, next.Core.Files.Recent(5)[0].Name));
        await next.Core.Connections.DisconnectAsync(id);
        Assert.Empty(next.Core.Files.Recent(5));
        Assert.Equal(HostProblem.Gone, (await Assert.ThrowsAsync<HostProblem>(() => next.Core.Files.ReadAllAsync(file.Id, default))).Code);
        Assert.Equal([6], summer.Content);
    }

    [Fact]
    public async Task A_new_picture_gets_a_name_of_its_own()
    {
        await using var server = new FakePixel();
        await using var app = new TestApp();
        var id = (await app.Core.ConnectAsync(server)).Id;
        server.Add("Sommer.matpixel");
        using var page = await app.StartAsync();
        var file = await FileOf(await page.PostAsync($"/host/places/{id}/save-as", new { name = "Sommer", folder = (string?)null }));
        Assert.Equal(("Sommer.matpixel", ""), (file.Name, file.Stamp));
        Assert.Equal("", (await app.Core.Files.DescribeAsync(file.Id)).Stamp);
        var written = await FileOf(await page.PutAsync($"/host/files/{file.Id}", [7], file.Stamp));
        Assert.Equal((file.Id, "Sommer (2).matpixel", "v1"), (written.Id, written.Name, written.Stamp));
        Assert.Equal("409 changed", await TestPage.ErrorOf(await page.PutAsync($"/host/files/{file.Id}", [8], "")));

        // A picture of some megabytes goes through piece by piece.
        var large = new byte[9_000_000];
        Random.Shared.NextBytes(large);
        written = await FileOf(await page.PutAsync($"/host/files/{file.Id}", large, written.Stamp));
        Assert.Equal(large, server.Pictures[1].Content);
        Assert.Equal(large, await (await page.GetAsync($"/host/files/{file.Id}")).Content.ReadAsByteArrayAsync());
        Assert.Equal(large, await app.Core.Files.ReadAllAsync(file.Id, default));
        server.IsFull = true;
        Assert.Equal("507 full", await TestPage.ErrorOf(await page.PutAsync($"/host/files/{file.Id}", large, written.Stamp)));
    }

    [Fact]
    public async Task A_picture_gets_a_link()
    {
        await using var server = new FakePixel();
        await using var app = new TestApp();
        var id = (await app.Core.ConnectAsync(server)).Id;
        var picture = server.Add("Sommer.matpixel");
        using var page = await app.StartAsync();
        var file = (await app.Core.Files.OpenAsync(id, [picture.Key], default))[0];
        var root = $"/host/files/{file.Id}";

        Assert.Equal("null", await (await page.GetAsync(root + "/link")).Content.ReadAsStringAsync());
        Task<HttpResponseMessage> View(string type) => page.SendAsync(HttpMethod.Put, root + "/view", new ByteArrayContent(Sample.Png()) { Headers = { ContentType = new MediaTypeHeaderValue(type) } });
        Assert.Equal(HttpStatusCode.NoContent, (await View("image/png")).StatusCode);
        Assert.Equal(Sample.Png(), picture.View);
        Assert.Equal("422 unreadable", await TestPage.ErrorOf(await View("image/svg+xml")));

        var link = await JsonOf(await page.SendAsync(HttpMethod.Put, root + "/link", JsonContent.Create(new { download = true, days = 30 })));
        Assert.Equal(("https://pixel.example.com/v/" + picture.Key, true, true), (link.GetProperty("url").GetString(), link.GetProperty("download").GetBoolean(), link.GetProperty("mail").GetBoolean()));
        Assert.StartsWith("2027-01-31", link.GetProperty("until").GetString());
        Assert.Equal((true, 30), picture.Link);
        Assert.Equal(HttpStatusCode.NoContent, (await page.PostAsync(root + "/link/mail", new { to = "ben@example.com", text = "Schau mal" })).StatusCode);
        Assert.Equal(["ben@example.com: Schau mal"], server.Mails);
        Assert.Equal("422 address", await TestPage.ErrorOf(await page.PostAsync(root + "/link/mail", new { to = "ben", text = "" })));
        Assert.Equal("502 mail", await TestPage.ErrorOf(await page.PostAsync(root + "/link/mail", new { to = "lost@example.com", text = "" })));

        // Only what belongs to a connection opens in the browser of the person.
        Assert.Equal(HttpStatusCode.NoContent, (await page.PostAsync("/host/visit", new { url = link.GetProperty("url").GetString() })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await page.PostAsync("/host/visit", new { url = file.Place!.Page })).StatusCode);
        foreach (var url in new[] { "https://evil.example/", "file:///c:/windows/notepad.exe", server.Address.ToString().Replace("127.0.0.1", "127.0.0.1@evil.example"), "https://pixel.example.com/other" })
            Assert.Equal("403 denied", await TestPage.ErrorOf(await page.PostAsync("/host/visit", new { url })));
        Assert.Equal([$"visit https://pixel.example.com/v/{picture.Key}", $"visit {file.Place!.Page}"], app.Host.Asked);

        Assert.Equal(HttpStatusCode.NoContent, (await page.SendAsync(HttpMethod.Delete, root + "/link")).StatusCode);
        Assert.Null(picture.Link);
        // A file of this computer has none.
        Assert.Equal("403 denied", await TestPage.ErrorOf(await page.GetAsync($"/host/files/{app.Core.Files.IdOf(app.Put("a.png", [1]))}/link")));
    }

    [Fact]
    public async Task A_place_that_is_away_or_has_forgotten_the_computer_says_so()
    {
        await using var server = new FakePixel();
        await using var app = new TestApp();
        var id = (await app.Core.ConnectAsync(server)).Id;
        var picture = server.Add("Sommer.matpixel");
        using var page = await app.StartAsync();
        await page.ListenAsync();
        var file = (await app.Core.Files.OpenAsync(id, [picture.Key], default))[0];
        async Task<string> State() => (await JsonOf(await page.GetAsync("/host/places"))).GetProperty("places")[0].GetProperty("state").GetString()!;

        server.IsAway = true;
        Assert.Equal("503 away", await TestPage.ErrorOf(await page.GetAsync($"/host/places/{id}/items")));
        Assert.Equal("503 away", await TestPage.ErrorOf(await page.PutAsync($"/host/files/{file.Id}", [1], file.Stamp)));
        Assert.Equal("away", await State());
        await page.EventAsync("places");
        server.IsAway = false;
        await app.Core.Connections.CheckAsync(id);
        await page.EventAsync("places", 2);
        Assert.Equal("ok", await State());

        server.EndDevices();
        Assert.Equal("401 signin", await TestPage.ErrorOf(await page.GetAsync($"/host/places/{id}/items")));
        Assert.Equal("signin", await State());
        Assert.True(app.Core.Connections.Find(id)!.Connection.NeedsSignIn);
        Assert.Equal("404 gone", await TestPage.ErrorOf(await page.GetAsync("/host/places/p0/items")));

        // Connected again: the file has the name it had.
        await app.Core.ConnectAsync(server);
        Assert.Equal("ok", await State());
        Assert.Equal(file.Stamp, (await app.Core.Files.DescribeAsync(file.Id)).Stamp);
        Assert.Equal(file.Id, (await app.Core.Files.OpenAsync(id, [picture.Key], default))[0].Id);
    }

    [Fact]
    public async Task An_open_picture_of_a_server_is_watched()
    {
        await using var server = new FakePixel();
        await using var app = new TestApp();
        var id = (await app.Core.ConnectAsync(server)).Id;
        var picture = server.Add("Sommer.matpixel");
        app.Core.Files.WatchPlaces = TimeSpan.FromSeconds(1);
        using var page = await app.StartAsync();
        await page.ListenAsync();
        var file = (await app.Core.Files.OpenAsync(id, [picture.Key], default))[0];
        await page.PostAsync("/host/state", new { name = "Sommer", pictures = 1, unsaved = 0, busy = false, files = new[] { new { id = file.Id, stamp = file.Stamp } } });
        picture.Version = 5;
        Assert.Equal("v5", (await page.EventAsync("changed")).GetProperty("file").GetProperty("stamp").GetString());
    }

    [Fact]
    public async Task A_picture_is_watched_on_when_its_stamp_could_not_be_kept()
    {
        await using var server = new FakePixel();
        await using var app = new TestApp();
        var id = (await app.Core.ConnectAsync(server)).Id;
        var picture = server.Add("Sommer.matpixel");
        app.Core.Files.WatchPlaces = TimeSpan.FromMilliseconds(50);
        var file = (await app.Core.Files.OpenAsync(id, [picture.Key], default))[0];
        var told = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var watch = new FileWatch(app.Core.Files, now => told.TrySetResult(now.Stamp), TimeSpan.FromMilliseconds(50));
        // Nothing can be written where a folder lies.
        var blocked = Directory.CreateDirectory(Path.Combine(app.Core.Paths.DataFolder, "files.json.new"));
        watch.Watch([(file.Id, file.Stamp)]);
        picture.Version = 5;
        await Task.Delay(1000);
        Assert.False(told.Task.IsCompleted);
        blocked.Delete();
        Assert.Equal("v5", await told.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task The_settings_of_the_editor_stay_and_come_from_elsewhere()
    {
        await using var app = new TestApp();
        using var page = await app.StartAsync();
        await page.ListenAsync();
        Assert.Equal("""{"value":null,"stamp":""}""", (await JsonOf(await page.GetAsync("/host/settings"))).ToString());
        Task<HttpResponseMessage> Put(object body) => page.SendAsync(HttpMethod.Put, "/host/settings", JsonContent.Create(body));
        var first = (await JsonOf(await Put(new { value = new { size = 20 } }))).GetProperty("stamp").GetString();
        var second = (await JsonOf(await Put(new { value = new { size = 30, name = "größer" } }))).GetProperty("stamp").GetString();
        Assert.NotEqual(first, second);
        var kept = await JsonOf(await page.GetAsync("/host/settings"));
        Assert.Equal((second, 30, "größer"), (kept.GetProperty("stamp").GetString(), kept.GetProperty("value").GetProperty("size").GetInt32(), kept.GetProperty("value").GetProperty("name").GetString()));
        Assert.Equal("422 unreadable", await TestPage.ErrorOf(await Put(new { value = new { text = new string('a', 70_000) } })));
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(new { value = 3 })).StatusCode);

        // Older than what is here, then newer.
        var settings = app.Core.EditorSettings;
        settings.Take(JsonDocument.Parse("""{"size":1}""").RootElement, DateTimeOffset.UtcNow.AddHours(-1));
        settings.Take(JsonDocument.Parse("""{"size":99}""").RootElement, DateTimeOffset.UtcNow.AddHours(1));
        var told = await page.EventAsync("settings");
        Assert.Equal((99, settings.Read().Stamp), (told.GetProperty("value").GetProperty("size").GetInt32(), told.GetProperty("stamp").GetString()));
        Assert.Single(page.Events, item => item.Name == "settings");
        // What the page saves then is the newest, whatever clock the other computer has.
        await Put(new { value = new { size = 5 } });
        await app.EndAsync();
        await using var next = new TestApp(app.Root);
        Assert.Equal(5, next.Core.EditorSettings.Read().Value!.Value.GetProperty("size").GetInt32());
    }

    [Fact]
    public async Task The_program_shows_a_place_in_the_editor()
    {
        await using var app = new TestApp();
        using var page = await app.StartAsync();
        app.Core.Editor.Browse("p1");
        app.Core.Editor.Browse("p2");
        await page.ListenAsync();
        Assert.Equal("p2", (await page.EventAsync("browse")).GetProperty("place").GetString());
        Assert.Single(page.Events, item => item.Name == "browse");
    }
}

internal static class PlaceHelp
{
    /// <summary>The way of the person through the browser.</summary>
    public static Task<Connection> ConnectAsync(this Core.Business.MatPixelApp core, FakeServer server, Action<string>? told = null, string kind = ConnectionKind.Server) =>
        core.Connections.ConnectAsync(kind, server.Address.ToString(), code => told?.Invoke("show " + code.Code), page => told?.Invoke("open " + page), default);
}

internal static class CoreLanguageTests
{
    /// <summary>The sentences in German until <paramref name="back"/> is disposed.</summary>
    public static void InGerman(out IDisposable back)
    {
        back = new Back(Core.Infrastructure.CoreLanguage.IsGerman);
        Core.Infrastructure.CoreLanguage.IsGerman = true;
    }

    private sealed class Back(bool isGerman) : IDisposable
    {
        public void Dispose() => Core.Infrastructure.CoreLanguage.IsGerman = isGerman;
    }
}
