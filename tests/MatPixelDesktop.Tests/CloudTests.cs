using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatCloud.Contract;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Places;
using MatPixelDesktop.Core.Storage;
using Xunit;

namespace MatPixelDesktop.Tests;

/// <summary>MatCloud: the pictures in the Drive, and what is the same on every computer of an account.</summary>
public sealed class CloudTests
{
    private static async Task<(IReadOnlyList<string> Way, IReadOnlyList<PlaceItem> Items, int Total)> ListAsync(TestApp app, string id, string folder = "", string search = "", int offset = 0, int limit = 60)
    {
        var list = await app.Core.Connections.AskAsync(id, place => place.ListAsync(new PlaceQuery(folder, search, offset, limit), default));
        return ([.. list.Way.Select(step => step.Name)], list.Items, list.Total);
    }

    /// <summary>The copy is the contract, letter by letter.</summary>
    [Fact]
    public void The_contract_is_a_copy()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "../../../../../src/MatPixelDesktop.Core/MatCloud");
        var lines = File.ReadAllLines(Path.Combine(folder, "matcloud.version"));
        var version = lines[0].Split(' ')[1];
        var files = lines.Skip(1).Where(line => line.Length > 0).ToDictionary(line => line[66..], line => line[..64]);
        Assert.Equal(files.Keys.Order(StringComparer.Ordinal), Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/')).Order(StringComparer.Ordinal));
        foreach (var (file, hash) in files)
        {
            var text = File.ReadAllText(Path.Combine(folder, file)).Replace("\r\n", "\n", StringComparison.Ordinal);
            Assert.StartsWith($"// MatCloud.Contract {version} ", text);
            Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant());
        }
    }

    [Fact]
    public async Task MatCloud_is_connected_in_the_browser()
    {
        await using var cloud = new FakeCloud();
        await using var app = new TestApp();
        List<string> told = [];
        var connection = await app.Core.ConnectAsync(cloud, told.Add, ConnectionKind.Cloud);
        Assert.Equal(["show KATZ-4711", $"open {cloud.Address}Connect?code=KATZ-4711"], told);
        Assert.Equal(("pixel", OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsLinux() ? "Linux" : "Windows"), (cloud.App, cloud.Platform));
        var status = app.Core.Connections.Find(connection.Id)!;
        Assert.Equal(("cloud", "MatCloud", "ok", "lena@example.com"), (status.Connection.Kind, status.Name, status.State, status.Connection.Account));
        Assert.Equal(new PlaceAbility(Saves: true, Folders: true, Search: true, Links: false), status.Ability);

        // There is one MatCloud.
        await using var other = new FakeCloud();
        await Assert.ThrowsAsync<ConnectException>(() => app.Core.ConnectAsync(other, kind: ConnectionKind.Cloud));
        await app.Core.Connections.DisconnectAsync(connection.Id);
        Assert.Equal(0, cloud.Connected);

        CoreLanguageTests.InGerman(out var back);
        using (back)
        {
            async Task<string> Refused(FakeServer server) => (await Assert.ThrowsAsync<ConnectException>(() => app.Core.ConnectAsync(server, kind: ConnectionKind.Cloud))).Message;
            cloud.IsAllowed = false;
            Assert.Equal("Der Computer wurde im Browser abgelehnt.", await Refused(cloud));
            cloud.IsOld = true;
            Assert.Equal("Dieses MatCloud ist zu alt für MatPixel.", await Refused(cloud));
            cloud.IsAway = true;
            Assert.Equal($"{cloud.Name} ist gerade nicht erreichbar.", await Refused(cloud));
            await using var pixel = new FakePixel();
            Assert.Equal("Unter dieser Adresse antwortet kein MatCloud.", await Refused(pixel));
        }
    }

    [Fact]
    public async Task The_folders_show_their_pictures()
    {
        await using var cloud = new FakeCloud();
        await using var app = new TestApp();
        var pictures = cloud.Folder("Bilder");
        cloud.Folder("Akten");
        var summer = cloud.Folder("Sommer", pictures);
        cloud.File("Brief.docx");
        cloud.File("Logo.psd");
        for (var number = 0; number < 5; number++) cloud.File($"See {number}.jpg", summer);
        cloud.File("Liste.xlsx", summer);
        cloud.File("Weg.png", summer).IsTrashed = true;
        cloud.File("Seegras.matpixel", summer);
        var id = (await app.Core.ConnectAsync(cloud, kind: ConnectionKind.Cloud)).Id;

        var top = await ListAsync(app, id);
        Assert.Empty(top.Way);
        Assert.Equal(["Akten", "Bilder", "Logo.psd"], top.Items.Select(item => item.Name));
        Assert.Equal((true, 3), (top.Items[1].IsFolder, top.Total));
        var inside = await ListAsync(app, id, top.Items[1].Key);
        var way = await ListAsync(app, id, Assert.Single(inside.Items).Key, limit: 4);
        Assert.Equal(["Bilder", "Sommer"], way.Way);
        Assert.Equal(["See 0.jpg", "See 1.jpg", "See 2.jpg", "See 3.jpg"], way.Items.Select(item => item.Name));
        Assert.Equal(6, way.Total);
        // The next page is out of the same list.
        var asked = cloud.CountOf("/items?");
        Assert.Equal(["See 4.jpg", "Seegras.matpixel"], (await ListAsync(app, id, summer.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), offset: 4)).Items.Select(item => item.Name));
        Assert.Equal(asked, cloud.CountOf("/items?"));
        Assert.Equal(["Seegras.matpixel"], (await ListAsync(app, id, search: "gras")).Items.Select(item => item.Name));

        Assert.Equal(HostProblem.Gone, (await Assert.ThrowsAsync<HostProblem>(() => ListAsync(app, id, "999"))).Code);
        Assert.Equal(HostProblem.Gone, (await Assert.ThrowsAsync<HostProblem>(() => ListAsync(app, id, "../account"))).Code);

        // Switched off by the administrator: the connection stays for the settings.
        cloud.HasDrive = false;
        await app.Core.Connections.CheckAsync(id);
        Assert.False(app.Core.Connections.Find(id)!.Ability.Saves);
        Assert.Equal(HostProblem.Denied, (await Assert.ThrowsAsync<HostProblem>(() => ListAsync(app, id))).Code);
    }

    [Fact]
    public async Task A_picture_is_opened_and_saved_in_the_Drive()
    {
        await using var cloud = new FakeCloud();
        await using var app = new TestApp();
        var folder = cloud.Folder("Bilder");
        var node = cloud.File("Sommer.matpixel", folder);
        var id = (await app.Core.ConnectAsync(cloud, kind: ConnectionKind.Cloud)).Id;
        using var page = await app.StartAsync();
        var key = node.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var file = Assert.Single((await PlaceTests.JsonOf(await page.PostAsync($"/host/places/{id}/open", new { keys = new[] { key } }))).Deserialize<List<PictureFile>>(JsonSerializerOptions.Web)!);
        Assert.Equal(("Sommer.matpixel", "Bilder", $"\"{key}-1\"", 3), (file.Name, file.Folder, file.Stamp, file.Size));
        Assert.Equal(new FilePlace(id, "cloud", "MatCloud", $"{cloud.Address}Drive/File/{key}"), file.Place);
        var read = await page.GetAsync($"/host/files/{file.Id}");
        Assert.Equal((file.Stamp, 3L), (read.Headers.GetValues("X-Stamp").Single(), read.Content.Headers.ContentLength));
        Assert.Equal([1, 2, 3], await read.Content.ReadAsByteArrayAsync());

        // MatCloud has no small pictures: the one of the editor is shown as long as the file is the same.
        async Task<string?> Small() => (await PlaceTests.JsonOf(await page.GetAsync($"/host/places/{id}/items?folder={folder.Id}"))).GetProperty("items")[0].GetProperty("picture").GetString();
        Assert.Null(await Small());
        file = await PlaceTests.FileOf(await page.PutAsync($"/host/files/{file.Id}", [4, 5], file.Stamp));
        Assert.Equal([4, 5], node.Content);
        Assert.Equal($"\"{key}-2\"", file.Stamp);
        await page.PutAsync($"/host/files/{file.Id}/preview", Sample.Png(20, 20));
        Assert.Equal(Sample.Png(20, 20), await (await page.GetAsync($"/host/places/{id}/pictures/{key}?v={await Small()}")).Content.ReadAsByteArrayAsync());

        // Somebody else has saved.
        (node.Content, node.Version) = ([9], 7);
        Assert.Null(await Small());
        var refused = await page.PutAsync($"/host/files/{file.Id}", [6], file.Stamp);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal($"\"{key}-7\"", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("file").GetProperty("stamp").GetString());
        Assert.Equal([9], node.Content);
        Assert.Equal($"\"{key}-8\"", (await PlaceTests.FileOf(await page.PutAsync($"/host/files/{file.Id}", [6], "*"))).Stamp);

        // A new one beside it gets a name of its own, and a key only when it is written.
        var made = await PlaceTests.FileOf(await page.PostAsync($"/host/places/{id}/save-as", new { name = "Sommer", folder = folder.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) }));
        Assert.Equal(("Sommer.matpixel", "Bilder", ""), (made.Name, made.Folder, made.Stamp));
        Assert.Equal(2, cloud.Nodes.Count);
        var written = await PlaceTests.FileOf(await page.PutAsync($"/host/files/{made.Id}", [7], ""));
        Assert.Equal((made.Id, "Sommer (2).matpixel", "Bilder"), (written.Id, written.Name, written.Folder));
        Assert.Equal([7], cloud.Nodes[^1].Content);
        Assert.Equal("409 changed", await TestPage.ErrorOf(await page.PutAsync($"/host/files/{made.Id}", [8], "")));
        Assert.Equal(HttpStatusCode.OK, (await page.PutAsync($"/host/files/{made.Id}", [8], written.Stamp)).StatusCode);

        // After a restart it is still the same file.
        await app.EndAsync();
        await using var next = new TestApp(app.Root, app.Tokens);
        Assert.Equal([8], await next.Core.Files.ReadAllAsync(made.Id, default));
        Assert.Equal([made.Id, file.Id], next.Core.Files.Recent(5).Select(known => known.Id).Order(Comparer<string>.Create((one, other) => one == made.Id ? -1 : other == made.Id ? 1 : 0)));
        cloud.IsFull = true;
        Assert.Equal(HostProblem.Full, (await Assert.ThrowsAsync<HostProblem>(() => next.Core.Files.WriteAsync(file.Id, new MemoryStream([1]), "*", default, 1))).Code);
        node.IsTrashed = true;
        Assert.Equal(HostProblem.Gone, (await Assert.ThrowsAsync<HostProblem>(() => next.Core.Files.DescribeAsync(file.Id))).Code);
    }

    [Fact]
    public async Task A_large_picture_goes_in_pieces()
    {
        await using var cloud = new FakeCloud();
        await using var app = new TestApp();
        var id = (await app.Core.ConnectAsync(cloud, kind: ConnectionKind.Cloud)).Id;
        using var page = await app.StartAsync();
        var large = new byte[70 * 1024 * 1024];
        Random.Shared.NextBytes(large);
        var file = await PlaceTests.FileOf(await page.PostAsync($"/host/places/{id}/save-as", new { name = "Groß", folder = (string?)null }));
        file = await PlaceTests.FileOf(await page.PutAsync($"/host/files/{file.Id}", large, ""));
        Assert.Equal(("Groß.matpixel", large.LongLength), (file.Name, file.Size));
        Assert.Equal(9, cloud.CountOf("/chunk?"));
        Assert.True(large.AsSpan().SequenceEqual(cloud.Nodes[0].Content));
        var read = await (await page.GetAsync($"/host/files/{file.Id}")).Content.ReadAsByteArrayAsync();
        Assert.True(large.AsSpan().SequenceEqual(read));
    }

    // ---------------------------------------------------------------------------------------- the same on every computer

    private static JsonElement Value(string json) => JsonDocument.Parse(json).RootElement;
    private static int? SizeOf(TestApp app) => app.Core.EditorSettings.Read().Value?.GetProperty("size").GetInt32();

    [Fact]
    public async Task The_settings_are_the_same_on_two_computers()
    {
        await using var cloud = new FakeCloud();
        await using var pc = new TestApp();
        await using var mac = new TestApp();
        pc.Core.EditorSettings.Save(Value("""{"size":20}"""));
        await pc.Core.ConnectAsync(cloud, kind: ConnectionKind.Cloud);
        await pc.Core.Sync.RoundAsync(default);
        var item = Assert.Single(cloud.Synced);
        Assert.Equal(("editor", "settings", """{"size":20}"""), (item.Collection, item.Key, item.Data));

        await mac.Core.ConnectAsync(cloud, kind: ConnectionKind.Cloud);
        await mac.Core.Sync.RoundAsync(default);
        Assert.Equal(20, SizeOf(mac));
        mac.Core.EditorSettings.Save(Value("""{"size":30}"""));
        await mac.Core.Sync.RoundAsync(default);
        await pc.Core.Sync.RoundAsync(default);
        Assert.Equal(30, SizeOf(pc));

        // Nothing new: nothing goes up again.
        var pushes = cloud.CountOf("/push");
        await pc.Core.Sync.RoundAsync(default);
        await mac.Core.Sync.RoundAsync(default);
        Assert.Equal(pushes, cloud.CountOf("/push"));

        // Both at once: the one who saved last.
        pc.Core.EditorSettings.Save(Value("""{"size":1}"""));
        await Task.Delay(20);
        mac.Core.EditorSettings.Save(Value("""{"size":2}"""));
        await mac.Core.Sync.RoundAsync(default);
        await pc.Core.Sync.RoundAsync(default);
        await mac.Core.Sync.RoundAsync(default);
        Assert.Equal((2, 2), (SizeOf(pc), SizeOf(mac)));

        // What nobody can read changes nothing.
        cloud.Put("editor", "settings", "[1,2", DateTimeOffset.UtcNow.AddHours(1));
        await pc.Core.Sync.RoundAsync(default);
        Assert.Equal(2, SizeOf(pc));
    }

    [Fact]
    public async Task What_comes_from_elsewhere_does_not_go_out_again()
    {
        await using var cloud = new FakeCloud();
        await using var pc = new TestApp();
        await using var mac = new TestApp();
        await pc.Core.ConnectAsync(cloud, kind: ConnectionKind.Cloud);
        await mac.Core.ConnectAsync(cloud, kind: ConnectionKind.Cloud);
        using var one = await pc.StartAsync();
        using var other = await mac.StartAsync();
        await one.ListenAsync();
        await other.ListenAsync();
        static HttpContent Body(string value) => new StringContent($$"""{"value":{{value}}}""", Encoding.UTF8, "application/json");
        await one.SendAsync(HttpMethod.Put, "/host/settings", Body("""{"size":20,"name":"a"}"""));
        var taken = await other.EventAsync("settings");
        // Both wait for changes now; an echo would come within a moment.
        await Task.Delay(1500);
        Assert.Equal((1, 1L), (cloud.CountOf("/push"), cloud.Revision));
        Assert.DoesNotContain(one.Events, item => item.Name == "settings");

        // The page saves what it has: that is no change, whatever the order of the words.
        var same = await PlaceTests.JsonOf(await other.SendAsync(HttpMethod.Put, "/host/settings", Body("""{"name":"a","size":20}""")));
        Assert.Equal(taken.GetProperty("stamp").GetString(), same.GetProperty("stamp").GetString());
        // The same value at a later moment is none either.
        cloud.Put("editor", "settings", """{"size":20,"name":"a"}""", DateTimeOffset.UtcNow.AddMinutes(5));
        await Task.Delay(1500);
        Assert.Equal((1, 2L), (cloud.CountOf("/push"), cloud.Revision));
        Assert.Single(other.Events, item => item.Name == "settings");
        Assert.Equal(same.GetProperty("stamp").GetString(), mac.Core.EditorSettings.Read().Stamp);

        // The clock of the other computer was ahead: what is saved here now still wins.
        await other.SendAsync(HttpMethod.Put, "/host/settings", Body("""{"size":21}"""));
        Assert.Equal(21, (await one.EventAsync("settings")).GetProperty("value").GetProperty("size").GetInt32());
        Assert.Equal(21, SizeOf(mac));
    }

    [Fact]
    public async Task A_change_elsewhere_reaches_the_open_editor()
    {
        await using var cloud = new FakeCloud();
        await using var app = new TestApp();
        await app.Core.ConnectAsync(cloud, kind: ConnectionKind.Cloud);
        using var page = await app.StartAsync();
        await page.ListenAsync();
        cloud.Put("editor", "settings", """{"size":77}""", DateTimeOffset.UtcNow);
        Assert.Equal(77, (await page.EventAsync("settings")).GetProperty("value").GetProperty("size").GetInt32());
        // And what the page saves goes up by itself.
        await page.SendAsync(HttpMethod.Put, "/host/settings", JsonContent.Create(new { value = new { size = 78 } }));
        for (var end = DateTime.UtcNow.AddSeconds(20); !cloud.Synced.Any(item => item.Data == """{"size":78}"""); await Task.Delay(50)) Assert.True(DateTime.UtcNow < end, "It did not go up.");
    }

    [Fact]
    public async Task A_connection_waits_for_the_sign_in_on_the_other_computer()
    {
        await using var cloud = new FakeCloud();
        await using var server = new FakePixel();
        await using var pc = new TestApp();
        await using var mac = new TestApp();
        var id = (await pc.Core.ConnectAsync(server)).Id;
        await pc.Core.ConnectAsync(cloud, kind: ConnectionKind.Cloud);
        await pc.Core.Sync.RoundAsync(default);
        var item = Assert.Single(cloud.Synced);
        Assert.Equal(("connections", id), (item.Collection, item.Key));
        // Where it is, and nothing a stranger could use.
        Assert.Equal($$"""{"kind":"server","address":"{{server.Address.ToString().TrimEnd('/')}}","name":"{{server.Name}}"}""", item.Data);

        await mac.Core.ConnectAsync(cloud, kind: ConnectionKind.Cloud);
        await mac.Core.Sync.RoundAsync(default);
        Assert.Equal((PlaceState.SignIn, server.Name), (mac.Core.Connections.Find(id)!.State, mac.Core.Connections.Find(id)!.Name));
        await mac.Core.ConnectAsync(server);
        Assert.Equal(PlaceState.Ok, mac.Core.Connections.Find(id)!.State);
        await mac.Core.Sync.RoundAsync(default);

        // Disconnected here: another computer that uses it keeps it, one that does not loses it.
        await using var third = new TestApp();
        await third.Core.ConnectAsync(cloud, kind: ConnectionKind.Cloud);
        await third.Core.Sync.RoundAsync(default);
        Assert.NotNull(third.Core.Connections.Find(id));
        await pc.Core.Connections.DisconnectAsync(id);
        await pc.Core.Sync.RoundAsync(default);
        Assert.True(Assert.Single(cloud.Synced).IsDeleted);
        await third.Core.Sync.RoundAsync(default);
        Assert.Null(third.Core.Connections.Find(id));
        await mac.Core.Sync.RoundAsync(default);
        Assert.Equal(PlaceState.Ok, mac.Core.Connections.Find(id)!.State);
        await mac.Core.Sync.RoundAsync(default);
        await pc.Core.Sync.RoundAsync(default);
        Assert.Null(pc.Core.Connections.Find(id));

        // Only what a person could have connected here.
        cloud.Put("connections", "p1", """{"kind":"server","address":"https://pixel.example.com"}""", DateTimeOffset.UtcNow);
        cloud.Put("connections", PlaceAddress.IdOf("server", "http://pixel.example.com"), """{"kind":"server","address":"http://pixel.example.com"}""", DateTimeOffset.UtcNow);
        cloud.Put("connections", PlaceAddress.IdOf("cloud", "https://cloud.example.com"), """{"kind":"cloud","address":"https://cloud.example.com"}""", DateTimeOffset.UtcNow);
        cloud.Put("connections", "p2", "nothing", DateTimeOffset.UtcNow);
        await pc.Core.Sync.RoundAsync(default);
        Assert.Equal(ConnectionKind.Cloud, Assert.Single(pc.Core.Connections.All).Connection.Kind);
    }

    [Fact]
    public async Task Another_account_begins_anew()
    {
        await using var cloud = new FakeCloud();
        await using var app = new TestApp();
        app.Core.EditorSettings.Save(Value("""{"size":20}"""));
        await app.Core.ConnectAsync(cloud, kind: ConnectionKind.Cloud);
        await app.Core.Sync.RoundAsync(default);
        await using var other = new FakeCloud { Account = "ben@example.com" };
        await app.Core.Connections.DisconnectAsync(app.Core.Connections.All[0].Connection.Id);
        await app.Core.Sync.RoundAsync(default);
        await app.Core.ConnectAsync(other, kind: ConnectionKind.Cloud);
        await app.Core.Sync.RoundAsync(default);
        Assert.Equal("""{"size":20}""", Assert.Single(other.Synced).Data);
    }

    [Fact]
    public async Task MatLauncher_hands_its_sign_in_over()
    {
        await using var cloud = new FakeCloud { Left = "left" };
        await using var app = new TestApp();
        var usual = CloudHandoff.Folder;
        try
        {
            CloudHandoff.Folder = app.Folder("handoff");
            await app.Core.Connections.TakeHandoverAsync();
            Assert.Empty(app.Core.Connections.All);
            cloud.IsAway = true;
            CloudHandoff.Write(CloudApps.Pixel, new DeviceHandoff(cloud.Address.ToString(), "left", "lena@example.com", DateTimeOffset.UtcNow.AddHours(1)));
            await app.Core.Connections.TakeHandoverAsync();
            // Away: the next start tries again.
            Assert.True(CloudHandoff.Exists(CloudApps.Pixel));
            cloud.IsAway = false;
            await app.Core.Connections.TakeHandoverAsync();
            Assert.Equal((PlaceState.Ok, "lena@example.com"), (Assert.Single(app.Core.Connections.All).State, app.Core.Connections.All[0].Connection.Account));
            Assert.False(CloudHandoff.Exists(CloudApps.Pixel));
        }
        finally { CloudHandoff.Folder = usual; }
    }
}
