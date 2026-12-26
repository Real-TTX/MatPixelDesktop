using Avalonia.Controls;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Tests;

/// <summary>Without a screen there is no native view: this one loads the page, listens and answers as the editor does, only without drawing anything.</summary>
internal sealed class FakeBrowser(BrowserOptions options) : IBrowser
{
    private Task _loading = Task.CompletedTask;
    public static FakeBrowser? Last { get; set; }
    public Control Control { get; } = new Border();
    public BrowserOptions Options { get; } = options;
    public TestPage? Page { get; private set; }
    public int Loads { get; private set; }
    public string Theme { get; private set; } = "";
    /// <summary>False: the page has hung up.</summary>
    public bool Answers { get; set; } = true;
    public event Action? Crashed;
    public event Action? Stuck { add { } remove { } }
    public Func<char?, bool>? OpensMenu { get; set; }
    /// <summary>How often the page got the keys.</summary>
    public int Focused { get; private set; }

    public Task StartAsync()
    {
        Last = this;
        return Task.CompletedTask;
    }

    public void Navigate(Uri address)
    {
        Page?.Dispose();
        Page = null;
        var (load, before) = (++Loads, _loading);
        _loading = Task.Run(async () =>
        {
            // One after the other: a page that is given up must not arrive after the one that took its place.
            await before.ContinueWith(_ => { }, TaskScheduler.Default);
            if (load != Loads) return;
            var page = await TestPage.EnterAsync(address);
            await page.ListenAsync();
            if (load != Loads)
            {
                page.Dispose();
                return;
            }
            Page = page;
            _ = LiveAsync(page);
        });
    }

    private async Task LiveAsync(TestPage page)
    {
        await page.EventAsync("theme");
        for (var closed = 0; ;)
        {
            await Task.Delay(30);
            if (page != Page) return;
            if (!Answers || page.Events.Count(item => item.Name == "close") == closed) continue;
            closed++;
            await page.PostAsync("/host/closed", new { });
        }
    }

    public void TakeFocus() => Focused++;
    public void GiveFocus() { }
    public void UseTheme(string theme) => Theme = theme;
    public Task RunAsync(string script) => Task.CompletedTask;
    public void Crash() => Crashed?.Invoke();

    /// <summary>What host.js tells the program.</summary>
    public Task SayAsync(string name, int pictures, params PictureFile[] files) => Page!.PostAsync("/host/state", new { name, pictures, unsaved = 0, busy = false, files = files.Select(file => new { id = file.Id, stamp = file.Stamp }) });
}
