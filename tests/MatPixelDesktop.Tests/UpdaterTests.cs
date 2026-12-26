using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MatPixelDesktop.Tests;

/// <summary>What the program does with a new version while it runs and when it ends.</summary>
public sealed class UpdaterTests
{
    [Fact]
    public async Task What_was_loaded_is_tried_once_at_the_end_and_never_while_Windows_logs_off()
    {
        if (!OperatingSystem.IsWindows()) return; // on a Mac the test host is no app that could be replaced
        await using var app = new TestApp();
        var paths = new AppPaths(app.Folder("updater")) { IsSeparate = true };
        var attempt = Path.Combine(Directory.CreateDirectory(paths.DataFolder).FullName, "update-attempt");
        var feed = new UpdateTests.Feed();
        feed.Put(7, "sieben"); // no program, so the setup cannot start: an installation that failed
        await WindowTests.InWindowAsync(RunAsync);

        async Task RunAsync()
        {
            // Every one is a start of the program. A package that is loaded costs three requests: the list, the list again, the package.
            Assert.Equal(3, await StartAsync(isLoggingOff: true));
            Assert.False(File.Exists(attempt));
            Assert.Equal(3, await StartAsync(isLoggingOff: false));
            Assert.Equal("7", File.ReadAllText(attempt));
            Assert.Equal(1, await StartAsync(isLoggingOff: false));
            feed.Put(8, "acht");
            Assert.Equal(3, await StartAsync(isLoggingOff: false));
            Assert.Equal("8", File.ReadAllText(attempt));
        }

        async Task<int> StartAsync(bool isLoggingOff)
        {
            var before = feed.Count;
            using var updater = new Updater(app.Core, new Updates(paths, new HttpClient(feed), Updates.Channel, 6, NullLogger.Instance));
            await updater.LookAsync();
            Assert.NotNull(updater.Found); // the settings offer it all the same
            updater.IsSessionEnding = isLoggingOff;
            updater.InstallAtEnd();
            return feed.Count - before;
        }
    }
}
