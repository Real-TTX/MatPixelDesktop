using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Storage;
using Xunit;

namespace MatPixelDesktop.Tests;

/// <summary>The orders of MatPhoto on the same computer: docs/EDIT.md of MatPixel, "On one computer".</summary>
public sealed class OrderTests
{
    private static string Order(TestApp app, object? order = null, string photo = "photo.png", string folder = "Auftrag")
    {
        Directory.CreateDirectory(app.Folder(folder));
        File.WriteAllBytes(Path.Combine(app.Folder(folder), photo), Sample.Png());
        var path = Path.Combine(app.Folder(folder), "order.mpedit");
        File.WriteAllText(path, order as string ?? JsonSerializer.Serialize(order ?? new { version = 1, app = "MatPhoto", photo, fileName = "IMG_2041.CR3", title = "IMG_2041 (bearbeitet)", place = "Sommer 2026", saves = new[] { "jpg", "png" } }));
        return path;
    }

    private static HttpContent Picture(byte[] content, string type) => new ByteArrayContent(content) { Headers = { ContentType = new MediaTypeHeaderValue(type) } };

    [Fact]
    public async Task The_photo_is_opened_and_the_copy_comes_back_into_the_folder()
    {
        await using var app = new TestApp();
        var path = Order(app);
        var folder = Path.GetDirectoryName(path)!;
        var file = await app.Core.Files.OpenAsync(path);
        // The ending says what is in it: the raw picture itself never comes here.
        Assert.Equal(("IMG_2041.png", "Sommer 2026", (FilePlace?)null), (file.Name, file.Folder, file.Place));
        Assert.Equal((file.Id, "MatPhoto", "IMG_2041 (bearbeitet)", "Sommer 2026", (string?)null), (file.Edit!.Id, file.Edit.App, file.Edit.Title, file.Edit.Place, file.Edit.Url));
        Assert.Equal(["jpg", "png"], file.Edit.Saves);

        using var page = await app.StartAsync();
        var read = await page.GetAsync($"/host/files/{file.Id}");
        Assert.Equal(("IMG_2041.png", "image/png"), (read.Headers.GetValues("X-Name").Single(), read.Content.Headers.ContentType!.MediaType));
        Assert.Equal(Sample.Png(), await read.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await page.PutAsync($"/host/files/{file.Id}/preview", Sample.Png(20, 20))).StatusCode);
        // Its folder will be gone: nothing for the start page.
        Assert.Empty(app.Core.Files.Recent(10));
        Assert.False(File.Exists(app.Core.Files.PreviewOf(file.Id)));
        // The photo stays as it is.
        Assert.Equal("403 denied", await TestPage.ErrorOf(await page.PutAsync($"/host/files/{file.Id}", [1], file.Stamp)));

        var saved = await page.SendAsync(HttpMethod.Put, $"/host/edits/{file.Id}", Picture([7, 8, 9], "image/jpeg"));
        Assert.Equal("""{"name":"IMG_2041 (bearbeitet).jpg","place":"Sommer 2026","url":null}""", await saved.Content.ReadAsStringAsync());
        Assert.Equal([7, 8, 9], File.ReadAllBytes(Path.Combine(folder, "result.jpg")));
        var answer = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "result.json"))).RootElement;
        Assert.Equal("result.jpg", answer.GetProperty("file").GetString());
        Assert.InRange(answer.GetProperty("at").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));

        // Once more, also after the next start of MatPixel, and as another kind of picture.
        await app.EndAsync();
        await using var next = new TestApp(app.Root, app.Tokens);
        Assert.Equal(file.Id, (await next.Core.Files.OpenAsync(path)).Id);
        using var later = await next.StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await later.SendAsync(HttpMethod.Put, $"/host/edits/{file.Id}", Picture([4], "image/jpeg"))).StatusCode);
        Assert.Equal([4], File.ReadAllBytes(Path.Combine(folder, "result.jpg")));
        Assert.Equal(HttpStatusCode.OK, (await later.SendAsync(HttpMethod.Put, $"/host/edits/{file.Id}", Picture([5, 6], "image/png"))).StatusCode);
        Assert.Equal("result.png", JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "result.json"))).RootElement.GetProperty("file").GetString());
        Assert.Equal(["order.mpedit", "photo.png", "result.jpg", "result.json", "result.png"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());

        // MatPhoto has cleaned up.
        Directory.Delete(folder, recursive: true);
        Assert.Equal("404 gone", await TestPage.ErrorOf(await later.SendAsync(HttpMethod.Put, $"/host/edits/{file.Id}", Picture([5], "image/png"))));
    }

    [Theory]
    [InlineData("../photo.png"), InlineData("..\\photo.png"), InlineData("sub/photo.png"), InlineData("C:\\photo.png"), InlineData("/photo.png"), InlineData("photo.png:other.png"), InlineData(".."), InlineData(""), InlineData("photo.exe"), InlineData("photo.matpixel")]
    public async Task A_name_never_leads_out_of_the_folder(string photo)
    {
        await using var app = new TestApp();
        File.WriteAllBytes(app.Folder("photo.png"), Sample.Png());
        var path = Order(app, new { version = 1, app = "MatPhoto", photo, fileName = "a.jpg", title = "a", place = "", saves = new[] { "jpg" } });
        Assert.Equal(HostProblem.Unreadable, (await Assert.ThrowsAsync<HostProblem>(() => app.Core.Files.OpenAsync(path))).Code);
    }

    [Fact]
    public async Task What_is_no_order_says_so()
    {
        await using var app = new TestApp();
        async Task<string> Wrong(string path) => (await Assert.ThrowsAsync<HostProblem>(() => app.Core.Files.OpenAsync(path))).Code;
        Assert.Equal("unreadable", await Wrong(Order(app, "no JSON")));
        Assert.Equal("unreadable", await Wrong(Order(app, new { version = 2, photo = "photo.png" })));
        Assert.Equal("unreadable", await Wrong(Order(app, new { version = 1, photo = "photo.png", saves = new[] { "exe" } })));
        Assert.Equal("unreadable", await Wrong(Order(app, "{\"version\":1,\"photo\":\"photo.png\",\"title\":\"" + new string('x', 70_000) + "\"}")));
        Assert.Equal("gone", await Wrong(app.Folder("weg.mpedit")));
        Assert.Equal("gone", await Wrong(Order(app, new { version = 1, photo = "weg.png" })));

        // What a name of the order could do elsewhere it does not: the title goes to the page as it is, a file name only without a way.
        var file = await app.Core.Files.OpenAsync(Order(app, new { version = 1, photo = "photo.png", fileName = "../../IMG.jpg", title = " ", place = (string?)null }));
        Assert.Equal(("photo.png", "photo", "", "MatPhoto"), (file.Name, file.Edit!.Title, file.Edit.Place, file.Edit.App));
    }

    [Fact]
    public async Task The_window_opens_an_order_like_a_file()
    {
        await using var app = new TestApp();
        await WindowTests.InWindowAsync(async () =>
        {
            App.UseLanguage("de");
            FakeBrowser.Last = null;
            Browsers.Make = options => new FakeBrowser(options);
            using var updater = new Updater(app.Core);
            var window = new MainWindow(app.Core, updater);
            window.Show();
            await window.OpenAsync([Order(app)]);
            await WindowTests.Until(() => window.IsEditing && FakeBrowser.Last?.Page is not null);
            var files = (await FakeBrowser.Last!.Page!.EventAsync("open")).GetProperty("files");
            Assert.Equal("MatPhoto", files[0].GetProperty("edit").GetProperty("app").GetString());
            Assert.Equal(files[0].GetProperty("id").GetString(), files[0].GetProperty("edit").GetProperty("id").GetString());

            await window.OpenAsync([Order(app, "nichts", folder: "Anderer Auftrag")]);
            Assert.Equal("order.mpedit: MatPixel kann diese Datei nicht lesen.", window.Current!.Message);
            window.Quit();
            await WindowTests.Until(() => !window.IsVisible);
        });
    }
}
