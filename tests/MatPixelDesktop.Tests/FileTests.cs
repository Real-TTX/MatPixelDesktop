using System.IO.Compression;
using MatPixelDesktop.Core.Storage;
using Xunit;

namespace MatPixelDesktop.Tests;

public sealed class FileTests
{
    private static Stream Bytes(params byte[] content) => new MemoryStream(content);

    [Fact]
    public async Task A_path_keeps_its_name_and_a_touched_file_its_stamp()
    {
        await using var app = new TestApp();
        var files = app.Core.Files;
        var path = app.Put("a.png", [1, 2, 3]);
        var id = files.IdOf(path);
        Assert.Matches("^k[a-z2-7]{15}$", id);
        Assert.Equal(id, files.IdOf(Path.Combine(app.Folder("Bilder"), "..", "Bilder", "a.png")));
        if (OperatingSystem.IsWindows()) Assert.Equal(id, files.IdOf(path.ToUpperInvariant()));

        await files.ReadAllAsync(id, default);
        var before = await files.DescribeAsync(id);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-9));
        Assert.Equal(before.Stamp, (await files.DescribeAsync(id)).Stamp);
        File.WriteAllBytes(path, [1, 2, 4]);
        Assert.NotEqual(before.Stamp, (await files.DescribeAsync(id)).Stamp);

        // The next start knows the same names.
        await using var next = new TestApp(app.Root);
        Assert.Equal(id, next.Core.Files.IdOf(path));
        Assert.Equal((await files.DescribeAsync(id)).Stamp, (await next.Core.Files.DescribeAsync(id)).Stamp);
    }

    [Fact]
    public async Task Somebody_reading_the_settings_does_not_keep_them_from_being_written()
    {
        await using var app = new TestApp();
        app.Core.Settings.Update(settings => settings with { Theme = "dark" });
        var reader = new FileStream(app.Core.Paths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Read);
        var closing = Task.Run(async () => { await Task.Delay(120); reader.Dispose(); });
        app.Core.Settings.Update(settings => settings with { Theme = "light" });
        await closing;
        Assert.Contains("light", File.ReadAllText(app.Core.Paths.SettingsFile));
    }

    [Fact]
    public async Task A_save_that_breaks_off_leaves_the_old_file()
    {
        await using var app = new TestApp();
        var files = app.Core.Files;
        var id = files.IdOf(app.Put("a.png", [1, 2, 3]));
        var stamp = (await files.DescribeAsync(id)).Stamp;
        await Assert.ThrowsAsync<OperationCanceledException>(() => files.WriteAsync(id, new Broken(), stamp, default));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(app.File("a.png")));
        Assert.Single(Directory.GetFileSystemEntries(app.Folder("Bilder")));

        // Only one of two at the same time gets through.
        var both = await Task.WhenAll(new byte[] { 4, 5 }.Select(async value =>
        {
            try { await files.WriteAsync(id, Bytes(value), stamp, default); return "written"; }
            catch (HostProblem problem) { return problem.Code; }
        }));
        Assert.Equal([HostProblem.Changed, "written"], both.Order());

        // What a power cut has left is cleared away after a day, not before.
        var (old, young) = (app.File(".x.matpixel-new"), app.File(".y.matpixel-new"));
        File.WriteAllText(old, "");
        File.WriteAllText(young, "");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));
        await using var next = new TestApp(app.Root);
        await next.Core.Files.WriteAsync(id, Bytes(6), "*", default);
        for (var round = 0; round < 50 && File.Exists(old); round++) await Task.Delay(50);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(young));
    }

    [Fact]
    public async Task What_goes_wrong_has_a_name()
    {
        await using var app = new TestApp();
        var files = app.Core.Files;
        async Task<string> Code(string path, string stamp = "*") => (await Assert.ThrowsAsync<HostProblem>(() => files.WriteAsync(files.IdOf(path), Bytes(1), stamp, default))).Code;

        Assert.Equal(HostProblem.Gone, await Code(app.File("nowhere/a.png")));
        var locked = app.Put("locked.png", [1]);
        File.SetAttributes(locked, FileAttributes.ReadOnly);
        if (OperatingSystem.IsWindows()) Assert.Equal(HostProblem.Denied, await Code(locked));
        File.SetAttributes(locked, FileAttributes.Normal);
        Assert.Equal([1], File.ReadAllBytes(locked));
        Assert.Equal(HostProblem.Gone, (await Assert.ThrowsAsync<HostProblem>(() => files.DescribeAsync(files.IdOf(app.Folder("Bilder"))))).Code);

        // A drive that is not there; a share would say the same.
        var away = OperatingSystem.IsWindows() ? Enumerable.Range('D', 23).Select(letter => $"{(char)letter}:\\").First(drive => !Directory.Exists(drive)) + "a.png" : "/Volumes/matpixel-not-there/a.png";
        Assert.Equal(HostProblem.Away, await Code(away));
        Assert.Equal(HostProblem.Away, (await Assert.ThrowsAsync<HostProblem>(() => files.DescribeAsync(files.IdOf(away)))).Code);
        Assert.Equal(HostProblem.Away, (await Assert.ThrowsAsync<HostProblem>(() => files.DescribeNewAsync(away))).Code);
    }

    [Fact]
    public async Task A_link_leads_to_the_file_and_stays_a_link()
    {
        await using var app = new TestApp();
        var target = app.Put("real.png", [1]);
        try { File.CreateSymbolicLink(app.File("link.png"), target); }
        // Windows allows it only to developers and administrators.
        catch (IOException) { return; }
        await app.Core.Files.WriteAsync(app.Core.Files.IdOf(app.File("link.png")), Bytes(1, 2), "*", default);
        Assert.Equal([1, 2], File.ReadAllBytes(target));
        Assert.NotNull(new FileInfo(app.File("link.png")).LinkTarget);
    }

    [Fact]
    public async Task The_start_page_knows_what_was_used_last()
    {
        await using var app = new TestApp();
        var files = app.Core.Files;
        string[] ids = [.. new[] { "a.png", "b.png", "c.png" }.Select(name => files.IdOf(app.Put(name, [1])))];
        Assert.Empty(files.Recent(10));
        foreach (var id in ids)
        {
            app.Time.Ahead += TimeSpan.FromMinutes(1);
            await files.ReadAllAsync(id, default);
        }
        app.Time.Ahead += TimeSpan.FromMinutes(1);
        await files.WriteAsync(ids[0], Bytes(2), "*", default);
        await files.ReadAllAsync(files.IdOf(app.Put("only-looked-at.png", [1])), default, isUsed: false);
        Assert.Equal([ids[0], ids[2], ids[1]], files.Recent(10).Select(file => file.Id));
        files.SavePreview(ids[0], Sample.Png());
        files.Leave(ids[0]);
        Assert.False(File.Exists(files.PreviewOf(ids[0])));
        Assert.True(File.Exists(app.File("a.png")));
        // The name is still good: a picture in the editor may belong to it.
        Assert.Equal("a.png", (await files.DescribeAsync(ids[0])).Name);
        files.LeaveAll();
        Assert.Empty(files.Recent(10));
    }

    [Fact]
    public async Task A_folder_shows_its_newest_pictures_and_small_ones_of_them()
    {
        await using var app = new TestApp();
        app.Put("notes.txt", [1]);
        app.Put(".hidden.png", Sample.Png());
        app.Put("photo.jpg", Sample.Png(1600, 800, SkiaSharp.SKEncodedImageFormat.Jpeg));
        app.Put("broken.png", [1, 2, 3]);
        using (var archive = ZipFile.Open(app.File("layers.matpixel"), ZipArchiveMode.Create))
        using (var stream = archive.CreateEntry("Thumbnails/thumbnail.png").Open()) stream.Write(Sample.Png());
        File.SetLastWriteTimeUtc(app.File("photo.jpg"), DateTime.UtcNow.AddHours(-1));
        File.SetLastWriteTimeUtc(app.File("broken.png"), DateTime.UtcNow.AddHours(-2));

        Assert.True(app.Core.Connect(app.Folder("Bilder") + Path.DirectorySeparatorChar));
        Assert.False(app.Core.Connect(app.Folder("Bilder")));
        var folder = Assert.Single(app.Core.Folders);
        Assert.Equal(("Bilder", false), (folder.Name, folder.IsOnNas));
        Assert.Equal(["layers.matpixel", "photo.jpg", "broken.png"], (await folder.NewestAsync(10)).Select(picture => picture.Name));

        Assert.Equal(Sample.Png(), app.Core.Previews.Of(app.File("layers.matpixel")));
        using var small = Sample.Read(app.Core.Previews.Of(app.File("photo.jpg"))!);
        Assert.Equal((320, 160), (small.Width, small.Height));
        Assert.Null(app.Core.Previews.Of(app.File("broken.png")));
        Assert.Null(app.Core.Previews.Of(app.File("not-there.png")));

        app.Core.Disconnect(folder.Path);
        Assert.Empty(app.Core.Folders);
        Assert.Equal(HostProblem.Gone, (await Assert.ThrowsAsync<HostProblem>(() => new PictureFolder(app.Folder("nowhere")).NewestAsync(3))).Code);
    }

    /// <summary>The page goes away in the middle of sending.</summary>
    private sealed class Broken : MemoryStream
    {
        private int _count;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_count++ > 0) throw new OperationCanceledException();
            buffer.Span[0] = 9;
            return ValueTask.FromResult(1);
        }
    }
}
