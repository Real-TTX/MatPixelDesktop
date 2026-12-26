using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Places;
using MatPixelDesktop.Core.Storage;
using SkiaSharp;
using Xunit;

namespace MatPixelDesktop.Tests;

/// <summary>The photos of a MatPhoto server: found in their albums, opened as MatPhoto shows them, and the copy goes back beside them.</summary>
public sealed class PhotoPlaceTests
{
    private const string Lake = "2026/2026.07.14 Sommer am See", Winter = "2026/2026.01.05 Winter", Mixed = "Verschiedenes";

    private static async Task<(IReadOnlyList<string> Way, IReadOnlyList<PlaceItem> Items, int Total)> ListAsync(TestApp app, string id, string folder = "", int offset = 0, int limit = 60)
    {
        var list = await app.Core.Connections.AskAsync(id, place => place.ListAsync(new PlaceQuery(folder, "", offset, limit), default));
        return ([.. list.Way.Select(step => step.Name)], list.Items, list.Total);
    }

    private static HttpContent Picture(byte[] content, string type) => new ByteArrayContent(content) { Headers = { ContentType = new MediaTypeHeaderValue(type) } };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_albums_are_folders_with_the_newest_first(bool isOld)
    {
        await using var server = new FakePhoto { IsOld = isOld, PageLimit = 3 };
        await using var app = new TestApp();
        var top = server.Add("", "Oben.jpg");
        for (var number = 0; number < 5; number++) server.Add(Lake, $"See {number}.jpg");
        server.Add(Lake, "Film.mp4", kind: "video");
        var snow = server.Add(Winter, "Schnee.jpg");
        server.Add(Mixed, "Tisch.jpg");
        var connection = await app.Core.ConnectAsync(server, kind: ConnectionKind.Photo);
        Assert.Equal(("photo", "Lena"), (connection.Kind, connection.Account));
        Assert.Equal(new PlaceAbility(Saves: false, Folders: true, Search: false, Links: false), app.Core.Connections.Find(connection.Id)!.Ability);

        // The only library is not worth a step of its own.
        var (way, items, total) = await ListAsync(app, connection.Id);
        Assert.Empty(way);
        Assert.Equal(["2026.07.14 Sommer am See", "2026.01.05 Winter", "Verschiedenes", "Oben.jpg"], items.Select(item => item.Name));
        Assert.Equal([true, true, true, false], items.Select(item => item.IsFolder));
        Assert.Equal((4, 6), (total, items[0].Count));
        Assert.All(items, item => Assert.Matches("^[A-Za-z0-9_~-]+$", item.Key));

        // Films are none of an editor's.
        var lake = await ListAsync(app, connection.Id, items[0].Key);
        Assert.Equal(["2026.07.14 Sommer am See"], lake.Way);
        Assert.Equal(["See 0.jpg", "See 1.jpg", "See 2.jpg", "See 3.jpg", "See 4.jpg"], lake.Items.Select(item => item.Name));
        Assert.Equal(5, lake.Total);
        Assert.Equal(new DateTime(2026, 7, 14, 8, 19, 0), lake.Items[0].Changed!.Value.LocalDateTime);

        // Page by page, also over the border between albums and photos.
        var asked = server.CountOf("/media?");
        Assert.Equal(["See 0.jpg", "See 1.jpg"], (await ListAsync(app, connection.Id, items[0].Key, limit: 2)).Items.Select(item => item.Name));
        Assert.Equal(["See 2.jpg", "See 3.jpg"], (await ListAsync(app, connection.Id, items[0].Key, 2, 2)).Items.Select(item => item.Name));
        Assert.Equal(["See 4.jpg"], (await ListAsync(app, connection.Id, items[0].Key, 4, 2)).Items.Select(item => item.Name));
        Assert.InRange(server.CountOf("/media?"), asked, asked + 2);
        Assert.Equal(["Verschiedenes", "Oben.jpg"], (await ListAsync(app, connection.Id, "", 2, 2)).Items.Select(item => item.Name));

        // What has changed there since.
        server.Move(snow, Lake);
        server.Remove(top);
        var after = await ListAsync(app, connection.Id, items[0].Key);
        Assert.Contains("Schnee.jpg", after.Items.Select(item => item.Name));
        Assert.Equal(["2026.07.14 Sommer am See", "Verschiedenes"], (await ListAsync(app, connection.Id)).Items.Select(item => item.Name));
    }

    [Fact]
    public async Task Several_libraries_come_first()
    {
        await using var server = new FakePhoto();
        await using var app = new TestApp();
        server.Libraries.Add(new FakePhoto.Library("2", "Verein", CanWrite: false));
        server.Add(Lake, "See.jpg");
        server.Add("Fest", "Zelt.jpg", library: "2");
        var id = (await app.Core.ConnectAsync(server, kind: ConnectionKind.Photo)).Id;
        var libraries = await ListAsync(app, id);
        Assert.Equal(["Familienfotos", "Verein"], libraries.Items.Select(item => item.Name));
        var albums = await ListAsync(app, id, libraries.Items[1].Key);
        Assert.Equal(["Verein"], albums.Way);
        var photos = await ListAsync(app, id, Assert.Single(albums.Items).Key);
        Assert.Equal(["Verein", "Fest"], photos.Way);

        // Who may only look has no copy to put back.
        var file = (await app.Core.Files.OpenAsync(id, [Assert.Single(photos.Items).Key], default))[0];
        Assert.Null(file.Edit);
        Assert.Equal(("Zelt.jpg", "Fest"), (file.Name, file.Folder));
        foreach (var folder in new[] { "..", "1~%", "../../secret", "3" }) Assert.Equal(HostProblem.Gone, (await Assert.ThrowsAsync<HostProblem>(() => ListAsync(app, id, folder))).Code);
    }

    [Fact]
    public async Task A_photo_is_opened_and_its_copy_goes_back_beside_it()
    {
        await using var server = new FakePhoto();
        await using var app = new TestApp();
        var developed = Sample.Png(90, 60, SKEncodedImageFormat.Jpeg);
        var raw = server.Add(Lake, "IMG_2041.CR3", developed: developed, original: [1, 2, 3]);
        var id = (await app.Core.ConnectAsync(server, kind: ConnectionKind.Photo)).Id;
        using var page = await app.StartAsync();
        var file = Assert.Single((await PlaceTests.JsonOf(await page.PostAsync($"/host/places/{id}/open", new { keys = new[] { "1~" + raw.Id } }))).Deserialize<List<PictureFile>>(JsonSerializerOptions.Web)!);
        Assert.Equal(("IMG_2041.jpg", "2026.07.14 Sommer am See", $"p{raw.Revision}"), (file.Name, file.Folder, file.Stamp));
        Assert.Equal(new FilePlace(id, "photo", server.Name, $"{server.Address}Photos#m{raw.Id}"), file.Place);
        Assert.Equal((file.Id, "MatPhoto", "2026.07.14 Sommer am See", $"{server.Address}Photos#m{raw.Id}"), (file.Edit!.Id, file.Edit.App, file.Edit.Place, file.Edit.Url));
        Assert.StartsWith("IMG_2041 (", file.Edit.Title);
        Assert.Equal(["jpg", "png"], file.Edit.Saves);

        var read = await page.GetAsync($"/host/files/{file.Id}");
        Assert.Equal(("IMG_2041.jpg", "image/jpeg", developed.Length), (read.Headers.GetValues("X-Name").Single(), read.Content.Headers.ContentType!.MediaType, (int)read.Content.Headers.ContentLength!));
        Assert.Equal(developed, await read.Content.ReadAsByteArrayAsync());
        // The photo itself never changes.
        Assert.Equal("403 denied", await TestPage.ErrorOf(await page.PutAsync($"/host/files/{file.Id}", [1], file.Stamp)));
        Assert.Equal("403 denied", await TestPage.ErrorOf(await page.PostAsync($"/host/places/{id}/save-as", new { name = "Neu", folder = (string?)null })));

        var saved = await PlaceTests.JsonOf(await page.SendAsync(HttpMethod.Put, $"/host/edits/{file.Id}", Picture([7, 8], "image/jpeg")));
        var copy = Assert.Single(server.Items, item => item.CopyOf == raw.Id);
        Assert.Equal(("IMG_2041 (bearbeitet).jpg", "2026.07.14 Sommer am See", $"{server.Address}Photos#m{copy.Id}"), (saved.GetProperty("name").GetString(), saved.GetProperty("place").GetString(), saved.GetProperty("url").GetString()));
        Assert.Equal([7, 8], copy.Saved);

        // Once more replaces the copy, also after a restart; the start page knows the photo.
        await app.EndAsync();
        await using var next = new TestApp(app.Root, app.Tokens);
        using var later = await next.StartAsync();
        Assert.Equal(file.Id, Assert.Single(next.Core.Files.Recent(5)).Id);
        Assert.Equal(file.Id, (await next.Core.Files.OpenAsync(id, ["1~" + raw.Id], default))[0].Id);
        Assert.Equal(HttpStatusCode.OK, (await later.SendAsync(HttpMethod.Put, $"/host/edits/{file.Id}", Picture([9], "image/png"))).StatusCode);
        Assert.Equal([9], Assert.Single(server.Items, item => item.CopyOf == raw.Id).Saved);
        server.IsFull = true;
        Assert.Equal("507 full", await TestPage.ErrorOf(await later.SendAsync(HttpMethod.Put, $"/host/edits/{file.Id}", Picture([9], "image/png"))));
        server.IsFull = false;
        server.Libraries[0] = server.Libraries[0] with { CanWrite = false };
        Assert.Equal("403 denied", await TestPage.ErrorOf(await later.SendAsync(HttpMethod.Put, $"/host/edits/{file.Id}", Picture([9], "image/png"))));
        server.Remove(raw);
        Assert.Equal("404 gone", await TestPage.ErrorOf(await later.GetAsync($"/host/files/{file.Id}")));
    }

    [Fact]
    public async Task The_name_says_what_comes()
    {
        await using var server = new FakePhoto();
        await using var app = new TestApp();
        var png = Sample.Png();
        var (untouched, developed) = (server.Add(Lake, "Karte.png", original: png), server.Add(Lake, "Brief.png", original: png, developed: Sample.Png(9, 9, SKEncodedImageFormat.Jpeg), hasDevelopment: true));
        var film = server.Add(Lake, "Film.mp4", kind: "video");
        var id = (await app.Core.ConnectAsync(server, kind: ConnectionKind.Photo)).Id;
        var files = await app.Core.Files.OpenAsync(id, ["1~" + untouched.Id, "1~" + developed.Id], default);
        Assert.Equal(["Karte.png", "Brief.jpg"], files.Select(file => file.Name));
        Assert.Equal(png, await app.Core.Files.ReadAllAsync(files[0].Id, default));
        Assert.Equal(HostProblem.Unreadable, (await Assert.ThrowsAsync<HostProblem>(() => app.Core.Files.OpenAsync(id, ["1~" + film.Id], default))).Code);
    }

    [Fact]
    public async Task An_older_MatPhoto_gives_the_files_that_can_be_shown()
    {
        await using var server = new FakePhoto { IsOld = true };
        await using var app = new TestApp();
        var (photo, raw) = (server.Add(Lake, "See.JPG"), server.Add(Lake, "See.CR3"));
        var id = (await app.Core.ConnectAsync(server, kind: ConnectionKind.Photo)).Id;
        using var page = await app.StartAsync();
        var file = (await app.Core.Files.OpenAsync(id, ["1~" + photo.Id], default))[0];
        Assert.Equal(("See.jpg", (FileEdit?)null), (file.Name, file.Edit));
        Assert.Equal(photo.Original, await app.Core.Files.ReadAllAsync(file.Id, default));
        Assert.Equal("422 unreadable", await TestPage.ErrorOf(await page.PostAsync($"/host/places/{id}/open", new { keys = new[] { "1~" + raw.Id } })));
        // It has been updated: the next look at it notices that.
        Assert.Equal(PlaceState.Ok, app.Core.Connections.Find(id)!.State);
    }

    [Fact]
    public async Task The_small_pictures_come_from_the_server()
    {
        await using var server = new FakePhoto();
        await using var app = new TestApp();
        var photo = server.Add(Lake, "See.jpg");
        var id = (await app.Core.ConnectAsync(server, kind: ConnectionKind.Photo)).Id;
        using var page = await app.StartAsync();
        var kept = await page.GetAsync($"/host/places/{id}/pictures/1~{photo.Id}?v=p1");
        Assert.Equal((HttpStatusCode.OK, "image/jpeg", true), (kept.StatusCode, kept.Content.Headers.ContentType!.MediaType, kept.Headers.CacheControl!.MaxAge > TimeSpan.FromDays(30)));
        // Only until MatPhoto has made the right one.
        photo.IsStandIn = true;
        Assert.False((await page.GetAsync($"/host/places/{id}/pictures/1~{photo.Id}?v=p1")).Headers.CacheControl!.MaxAge > TimeSpan.Zero);
        photo.Thumb = null;
        Assert.Equal(HttpStatusCode.NotFound, (await page.GetAsync($"/host/places/{id}/pictures/1~{photo.Id}")).StatusCode);
    }

    [Fact]
    public async Task A_MatPhoto_that_has_forgotten_the_computer_is_connected_again()
    {
        await using var server = new FakePhoto();
        await using var app = new TestApp();
        var id = (await app.Core.ConnectAsync(server, kind: ConnectionKind.Photo)).Id;
        server.EndDevices();
        Assert.Equal(HostProblem.SignIn, (await Assert.ThrowsAsync<HostProblem>(() => ListAsync(app, id))).Code);
        Assert.Equal(PlaceState.SignIn, app.Core.Connections.Find(id)!.State);
        Assert.Equal(id, (await app.Core.ConnectAsync(server, kind: ConnectionKind.Photo)).Id);
        Assert.Equal(PlaceState.Ok, app.Core.Connections.Find(id)!.State);

        server.IsAllowed = false;
        await Assert.ThrowsAsync<ConnectException>(() => app.Core.ConnectAsync(server, kind: ConnectionKind.Photo));
        await app.Core.Connections.DisconnectAsync(id);
        Assert.Empty(app.Core.Connections.All);
    }
}
