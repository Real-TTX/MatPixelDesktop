using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Storage;
using Xunit;

namespace MatPixelDesktop.Tests;

/// <summary>The other end of docs/HOST.md of MatPixel, asked the way its page asks.</summary>
public sealed class ServiceTests
{
    [Fact]
    public async Task Only_the_page_of_this_window_gets_an_answer()
    {
        await using var app = new TestApp();
        using var page = await app.StartAsync();
        async Task<HttpStatusCode> Ask(Action<HttpRequestMessage> change, HttpMethod? method = null, string path = "/host/fonts") => (await page.SendAsync(method ?? HttpMethod.Get, path, change: change)).StatusCode;

        Assert.Equal(HttpStatusCode.OK, await Ask(_ => { }));
        Assert.Equal(HttpStatusCode.Forbidden, await Ask(request => request.Headers.Remove("X-MatPixel")));
        Assert.Equal(HttpStatusCode.Forbidden, await Ask(request => request.Headers.Add("Sec-Fetch-Site", "cross-site")));
        // Another name for this computer, given by a foreign site.
        Assert.Equal(HttpStatusCode.Forbidden, await Ask(request => request.Headers.Host = $"evil.example:{page.Address.Port}"));
        Assert.Equal(HttpStatusCode.Forbidden, await Ask(request => { request.Headers.Remove("Origin"); request.Headers.Add("Origin", "https://evil.example"); }, HttpMethod.Post, "/host/closed"));
        Assert.Equal(HttpStatusCode.Forbidden, await Ask(request => request.Headers.Remove("Origin"), HttpMethod.Post, "/host/closed"));
        Assert.Equal(HttpStatusCode.NoContent, await Ask(_ => { }, HttpMethod.Post, "/host/closed"));

        // Without the key: neither the page nor its files nor the events.
        using var stranger = new HttpClient();
        foreach (var path in new[] { "/Editor", "/css/editor.css", "/host/events", "/app/enter?key=0000", "/app/enter" })
            Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync(page.Origin + path)).StatusCode);
    }

    [Theory]
    [InlineData("de"), InlineData("en")]
    public async Task The_page_is_the_one_of_MatPixel(string language)
    {
        var before = Core.Infrastructure.CoreLanguage.IsGerman;
        try
        {
            Core.Infrastructure.CoreLanguage.IsGerman = language == "de";
            await using var app = new TestApp();
            app.Core.Settings.Update(settings => settings with { Theme = "dark" });
            using var page = await app.StartAsync();
            var html = page.Html;

            Assert.Contains($"<html lang=\"{language}\"", html);
            Assert.Contains("data-app=\"matpixel\" data-look=\"airy\" data-theme-color=\"own\" data-scheme=\"standard\" data-theme=\"dark\">", html);
            Assert.Contains(language == "de" ? "data-dlg-cancel=\"Abbrechen\"" : "data-dlg-cancel=\"Cancel\"", html);
            Assert.Contains("id=\"mp-editor\"", html);
            Assert.Contains("<symbol", html);
            // Nothing of the source is left, and nothing of the server.
            Assert.DoesNotContain("@", Regex.Replace(html, "<script type=\"application/json\".*?</script>|@media", "", RegexOptions.Singleline));
            Assert.DoesNotContain("~/", html);
            Assert.DoesNotContain("asp-", html);
            Assert.DoesNotContain("pwa.js", html);
            Assert.DoesNotContain("manifest", html);
            Assert.DoesNotContain("data-page-token", html);

            JsonElement Block(string id) => JsonDocument.Parse(Regex.Match(html, $"<script type=\"application/json\" id=\"{id}\">(.*?)</script>", RegexOptions.Singleline).Groups[1].Value).RootElement;
            var config = Block("mp-config");
            Assert.Equal("test", config.GetProperty("version").GetString());
            Assert.Equal(JsonValueKind.Null, config.GetProperty("user").ValueKind);
            Assert.Equal("MatPixel", config.GetProperty("host").GetProperty("name").GetString());
            Assert.Equal(OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "mac" : "linux", config.GetProperty("host").GetProperty("os").GetString());
            Assert.Equal(["heic", "heif", "tif", "tiff"], config.GetProperty("host").GetProperty("reads").EnumerateArray().Select(item => item.GetString()));
            Assert.Equal(["webp"], config.GetProperty("host").GetProperty("writes").EnumerateArray().Select(item => item.GetString()));
            Assert.All(Block("mp-texts").EnumerateObject(), text => Assert.StartsWith("Js.", text.Name));
            Assert.True(Block("mp-texts").EnumerateObject().Count() > 100);

            // Every address in the page leads somewhere, and the scripts are really scripts.
            var addresses = Regex.Matches(html, "(?:src|href)=\"(/[^\"]+)\"").Select(match => match.Groups[1].Value).ToList();
            Assert.Contains("/js/pixel/editor.js", addresses);
            Assert.Contains(addresses, address => address.StartsWith("/css/editor.css?v=", StringComparison.Ordinal));
            foreach (var address in addresses)
            {
                var file = await page.GetAsync(address);
                Assert.True(file.IsSuccessStatusCode, address);
                if (address.Contains(".js")) Assert.Equal("text/javascript", file.Content.Headers.ContentType!.MediaType);
            }
        }
        finally { Core.Infrastructure.CoreLanguage.IsGerman = before; }
    }

    [Fact]
    public async Task The_rules_for_the_browser_are_those_of_the_server()
    {
        await using var app = new TestApp();
        using var page = await app.StartAsync();
        var answer = await page.GetAsync("/css/editor.css");
        var policy = answer.Headers.GetValues("Content-Security-Policy").Single();
        Assert.StartsWith("default-src 'self'; script-src 'self'", policy);
        Assert.Contains("frame-ancestors 'none'", policy);
        Assert.Equal("nosniff", answer.Headers.GetValues("X-Content-Type-Options").Single());

        // Unchanged files are not sent again, and nothing outside wwwroot is sent at all.
        Assert.Equal(HttpStatusCode.NotModified, (await page.SendAsync(HttpMethod.Get, "/css/editor.css", change: request => request.Headers.IfNoneMatch.Add(answer.Headers.ETag!))).StatusCode);
        foreach (var path in new[] { "/../Infrastructure.cs", "/%2e%2e/Infrastructure.cs", "/..%2fInfrastructure.cs", "/Pages/Editor.cshtml", "/js/nothing.js" }) Assert.Equal(HttpStatusCode.NotFound, (await page.GetAsync(path)).StatusCode);
        // A link to a page of the server leaves the editor where it is.
        Assert.Equal(HttpStatusCode.NoContent, (await page.SendAsync(HttpMethod.Get, "/Login", change: request => request.Headers.Add("Sec-Fetch-Mode", "navigate"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await page.GetAsync("/")).StatusCode);
        Assert.Equal(["show Home"], app.Host.Asked);
    }

    [Fact]
    public async Task Open_read_save_and_the_question_when_somebody_else_was_faster()
    {
        await using var app = new TestApp();
        using var page = await app.StartAsync();
        app.Host.ToOpen = [app.Put("Sommer ä.png", Sample.Png())];
        var file = Assert.Single(await page.OpenAsync());
        Assert.Equal(("Sommer ä.png", "Bilder", Sample.Png().Length), (file.Name, file.Folder, (int)file.Size));
        Assert.DoesNotContain(app.Root, JsonSerializer.Serialize(file));

        var read = await page.GetAsync($"/host/files/{file.Id}");
        Assert.Equal(Sample.Png(), await read.Content.ReadAsByteArrayAsync());
        Assert.Equal(file.Stamp, read.Headers.GetValues("X-Stamp").Single());
        Assert.Equal("Sommer ä.png", Uri.UnescapeDataString(read.Headers.GetValues("X-Name").Single()));

        var saved = (await (await page.PutAsync($"/host/files/{file.Id}", [1, 2, 3], file.Stamp)).Content.ReadFromJsonAsync<PictureFile>())!;
        Assert.Equal([1, 2, 3], File.ReadAllBytes(app.File("Sommer ä.png")));
        Assert.Equal((file.Id, 3L), (saved.Id, saved.Size));
        Assert.NotEqual(file.Stamp, saved.Stamp);

        // The old stamp is not good any more, and a change of another program neither.
        Assert.Equal("409 changed", await TestPage.ErrorOf(await page.PutAsync($"/host/files/{file.Id}", [4], file.Stamp)));
        app.Put("Sommer ä.png", [9, 9]);
        var refused = await page.PutAsync($"/host/files/{file.Id}", [4], saved.Stamp);
        var there = (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("file");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal((file.Id, 2), (there.GetProperty("id").GetString(), there.GetProperty("size").GetInt32()));
        Assert.Equal([9, 9], File.ReadAllBytes(app.File("Sommer ä.png")));
        Assert.True((await page.PutAsync($"/host/files/{file.Id}", [4], "*")).IsSuccessStatusCode);
        Assert.Equal([4], File.ReadAllBytes(app.File("Sommer ä.png")));

        // Gone, and written anyway.
        File.Delete(app.File("Sommer ä.png"));
        Assert.Equal("404 gone", await TestPage.ErrorOf(await page.GetAsync($"/host/files/{file.Id}")));
        Assert.Equal("404 gone", await TestPage.ErrorOf(await page.PutAsync($"/host/files/{file.Id}", [5], saved.Stamp)));
        Assert.True((await page.PutAsync($"/host/files/{file.Id}", [5], "*")).IsSuccessStatusCode);
        Assert.Equal("404 gone", await TestPage.ErrorOf(await page.GetAsync("/host/files/k-unknown")));
        Assert.Single(Directory.GetFileSystemEntries(app.Folder("Bilder")));
    }

    [Fact]
    public async Task Save_as_names_a_file_and_writes_it_later()
    {
        await using var app = new TestApp();
        using var page = await app.StartAsync();
        Assert.Equal("null", await (await page.PostAsync("/host/save-as", new { name = "Sommer", type = "matpixel" })).Content.ReadAsStringAsync());
        app.Host.ToSave = app.File("Sommer.matpixel");
        var file = (await (await page.PostAsync("/host/save-as", new { name = "Mein/Bild: neu?", type = "matpixel" })).Content.ReadFromJsonAsync<PictureFile>())!;
        Assert.Equal("save Mein-Bild- neu- matpixel", app.Host.Asked[^1]);
        Assert.Equal(("Sommer.matpixel", "", 0L), (file.Name, file.Stamp, file.Size));
        Assert.False(File.Exists(app.File("Sommer.matpixel")));
        var saved = (await (await page.PutAsync($"/host/files/{file.Id}", [1], "")).Content.ReadFromJsonAsync<PictureFile>())!;
        Assert.Equal([1], File.ReadAllBytes(app.File("Sommer.matpixel")));
        // Meanwhile there is one: "new" would write over it.
        Assert.Equal("409 changed", await TestPage.ErrorOf(await page.PutAsync($"/host/files/{file.Id}", [2], "")));
        // The dialog has asked before it gives an old file back: with its stamp it may be written.
        var again = (await (await page.PostAsync("/host/save-as", new { name = "Sommer", type = "matpixel" })).Content.ReadFromJsonAsync<PictureFile>())!;
        Assert.Equal(saved, again);
        Assert.Equal(HttpStatusCode.BadRequest, (await page.PostAsync("/host/save-as", new { name = "Sommer", type = "exe" })).StatusCode);
    }

    [Fact]
    public async Task Events_wait_for_the_page_and_tell_of_a_change_only_once()
    {
        await using var app = new TestApp();
        using var page = await app.StartAsync();
        app.Core.Editor.Open([await app.Core.Files.DescribeAsync(app.Core.Files.IdOf(app.Put("a.png", Sample.Png())))]);
        app.Core.Editor.New();
        await page.ListenAsync();
        await page.EventAsync("new");
        Assert.Equal(["theme", "open", "new"], page.Events.Select(item => item.Name));
        Assert.Equal("system", page.Events[0].Data.GetProperty("theme").GetString());
        var file = page.Events[1].Data.GetProperty("files")[0].Deserialize<PictureFile>(JsonSerializerOptions.Web)!;
        app.Core.Editor.Theme = "light";
        Assert.Equal("light", (await page.EventAsync("theme", 2)).GetProperty("theme").GetString());

        // The page tells what is open; its own saving is no news.
        Task Say(string stamp) => page.PostAsync("/host/state", new { name = "a", pictures = 1, unsaved = 1, busy = false, files = new[] { new { id = file.Id, stamp } } });
        await Say(file.Stamp);
        Assert.Equal(new EditorState { Name = "a", Pictures = 1, Unsaved = 1 }, app.Host.State);
        var saved = (await (await page.PutAsync($"/host/files/{file.Id}", [1, 2], file.Stamp)).Content.ReadFromJsonAsync<PictureFile>())!;
        await Say(saved.Stamp);
        await Task.Delay(3500);
        Assert.DoesNotContain(page.Events, item => item.Name == "changed");

        app.Put("a.png", [1, 2, 3]);
        var changed = (await page.EventAsync("changed")).GetProperty("file");
        Assert.Equal((file.Id, 3), (changed.GetProperty("id").GetString(), changed.GetProperty("size").GetInt32()));
        // Whoever goes on with the old one is not asked every few seconds.
        await Say(saved.Stamp);
        await Task.Delay(3500);
        Assert.Single(page.Events, item => item.Name == "changed");
    }

    [Fact]
    public async Task Whoever_is_asked_when_saving_is_not_asked_a_second_time_at_once()
    {
        await using var app = new TestApp();
        var file = await app.Core.Files.OpenAsync(app.Put("a.png", Sample.Png()));
        var told = new List<string>();
        await using var watch = new FileWatch(app.Core.Files, now => { lock (told) told.Add(now.Stamp); }, TimeSpan.FromMilliseconds(50)) { Quiet = TimeSpan.FromSeconds(1) };
        int Count() { lock (told) return told.Count; }
        watch.Watch([(file.Id, file.Stamp)]);
        watch.Refused(file.Id);
        app.Put("a.png", [1]);
        await Task.Delay(500);
        Assert.Equal(0, Count());
        // Later the new one is offered, once.
        await WindowTests.Until(() => Count() == 1);
        await Task.Delay(300);
        Assert.Equal(1, Count());
    }

    [Fact]
    public async Task A_change_while_MatPixel_was_closed_is_told_when_the_pictures_are_back()
    {
        await using var app = new TestApp();
        PictureFile file;
        using (var page = await app.StartAsync())
        {
            app.Host.ToOpen = [app.Put("a.png", Sample.Png())];
            file = Assert.Single(await page.OpenAsync());
            await page.GetAsync($"/host/files/{file.Id}");
        }
        var port = app.Core.Editor.Port;
        await app.EndAsync();
        app.Put("a.png", [7]);

        // The same address and the same name for the file.
        await using var next = new TestApp(app.Root);
        using var restored = await next.StartAsync();
        Assert.Equal(port, next.Core.Editor.Port);
        await restored.ListenAsync();
        await restored.PostAsync("/host/state", new { name = "a", pictures = 1, unsaved = 1, busy = false, files = new[] { new { id = file.Id, stamp = file.Stamp } } });
        Assert.Equal(file.Id, (await restored.EventAsync("changed")).GetProperty("file").GetProperty("id").GetString());
        Assert.Equal([7], await (await restored.GetAsync($"/host/files/{file.Id}")).Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Closing_waits_for_the_page_and_not_for_ever()
    {
        await using var app = new TestApp();
        using var page = await app.StartAsync();
        Assert.True(await app.Core.Editor.CloseAsync(TimeSpan.FromSeconds(5)));
        await page.ListenAsync();
        var closing = app.Core.Editor.CloseAsync(TimeSpan.FromSeconds(20));
        await page.EventAsync("close");
        Assert.False(closing.IsCompleted);
        await page.PostAsync("/host/closed", new { });
        Assert.True(await closing);
        Assert.False(await app.Core.Editor.CloseAsync(TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public async Task The_clipboard_previews_formats_fonts_and_the_way_back()
    {
        await using var app = new TestApp();
        using var page = await app.StartAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await page.GetAsync("/host/clipboard")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await page.PutAsync("/host/clipboard", Sample.Png())).StatusCode);
        Assert.Equal(Sample.Png(), await (await page.GetAsync("/host/clipboard")).Content.ReadAsByteArrayAsync());
        Assert.Equal("422 unreadable", await TestPage.ErrorOf(await page.PutAsync("/host/clipboard", [1, 2, 3, 4])));

        app.Host.ToOpen = [app.Put("a.png", Sample.Png())];
        var file = Assert.Single(await page.OpenAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await page.PutAsync($"/host/files/{file.Id}/preview", Sample.Png())).StatusCode);
        Assert.Equal(Sample.Png(), File.ReadAllBytes(app.Core.Files.PreviewOf(file.Id)));
        Assert.Equal("422 unreadable", await TestPage.ErrorOf(await page.GetAsync($"/host/files/{file.Id}/picture")));

        var webp = await page.SendAsync(HttpMethod.Post, "/host/encode?type=webp&quality=90", new ByteArrayContent(Sample.Png()));
        Assert.Equal("image/webp", webp.Content.Headers.ContentType!.MediaType);
        Assert.Equal("RIFF"u8.ToArray(), (await webp.Content.ReadAsByteArrayAsync())[..4]);
        Assert.Equal("422 unreadable", await TestPage.ErrorOf(await page.SendAsync(HttpMethod.Post, "/host/encode?type=webp", new ByteArrayContent([1, 2, 3, 4]))));

        var fonts = (await (await page.GetAsync("/host/fonts")).Content.ReadFromJsonAsync<List<string>>())!;
        Assert.Contains(OperatingSystem.IsWindows() ? "Arial" : OperatingSystem.IsMacOS() ? "Helvetica" : "DejaVu Sans", fonts);
        Assert.DoesNotContain(fonts, name => name[0] is '.' or '@');
        foreach (var (name, asked) in new[] { ("home", "show Home"), ("settings", "show Settings"), ("about", "show About") })
        {
            await page.PostAsync("/host/show", new { page = name });
            Assert.Equal(asked, app.Host.Asked[^1]);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await page.PostAsync("/host/show", new { page = "elsewhere" })).StatusCode);
    }

    [Fact]
    public async Task The_address_stays_the_same_and_gives_way_only_for_once()
    {
        await using var first = new TestApp();
        using var page = await first.StartAsync();
        var port = first.Core.Editor.Port;
        Assert.InRange(port, MatPixelApp.PreferredPort, MatPixelApp.PreferredPort + 20);

        // Another person at the same computer has an address of their own.
        await using var second = new TestApp();
        using var other = await second.StartAsync();
        Assert.NotEqual(port, second.Core.Editor.Port);
        Assert.Equal(second.Core.Editor.Port, second.Core.Settings.Read().Port);

        // A program that has taken the address moves MatPixel only until the next start.
        await using var third = new TestApp();
        third.Core.Settings.Update(settings => settings with { Port = port });
        using var moved = await third.StartAsync();
        Assert.NotEqual(port, third.Core.Editor.Port);
        Assert.False(third.Core.IsAtUsualAddress);
        Assert.Equal(port, third.Core.Settings.Read().Port);
    }

    /// <summary>MATPIXEL_WEB: a checkout of MatPixel instead of the packed files.</summary>
    [Fact]
    public async Task The_files_can_come_from_a_checkout()
    {
        var submodule = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../external/MatPixel/src/MatPixel"));
        using var checkout = new TemporaryFolder();
        var folder = checkout.Path;
        var root = Path.Combine(folder, "src", "MatPixel");
        foreach (var file in Directory.EnumerateFiles(submodule, "*", SearchOption.AllDirectories).Where(file => !file.Contains("Migrations")))
        {
            var copy = Path.Combine(root, Path.GetRelativePath(submodule, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
        // The kinds of files a worker and a style sheet load: with another type the browser refuses them.
        (string File, string Type)[] kinds = [("fonts/a.woff2", "font/woff2"), ("fonts/b.ttf", "font/ttf"), ("lib/some/c.js", "text/javascript"), ("lib/some/d.mjs", "text/javascript"), ("lib/some/e.wasm", "application/wasm"), ("css/f.css", "text/css")];
        foreach (var (file, _) in kinds)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, "wwwroot", file))!);
            await File.WriteAllTextAsync(Path.Combine(root, "wwwroot", file), "x");
        }
        Environment.SetEnvironmentVariable(WebContent.FolderVariable, folder);
        try
        {
            await using var app = new TestApp();
            Assert.Equal(Path.Combine(folder, "src", "MatPixel"), app.Core.Web.Folder);
            using var page = await app.StartAsync();
            Assert.Contains("/js/pixel/editor.js", page.Html);
            Assert.True((await page.GetAsync("/css/editor.css")).IsSuccessStatusCode);
            foreach (var (file, type) in kinds) Assert.Equal(type, (await page.GetAsync("/" + file)).Content.Headers.ContentType?.MediaType);
            Assert.Equal(HttpStatusCode.NotFound, (await page.GetAsync("/..%2f..%2fREADME.md")).StatusCode);
        }
        finally { Environment.SetEnvironmentVariable(WebContent.FolderVariable, null); }
    }

    private sealed class TemporaryFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("matpixel-web-").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
