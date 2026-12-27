using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using MatDesktop;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Controls;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Dialogs;
using MatPixelDesktop.Pages;
using SkiaSharp;
using Xunit;
using static MatPixelDesktop.Tests.WindowTests;

namespace MatPixelDesktop.Tests;

/// <summary>Open, save and share with everything MatPixel is connected to, in windows of its own.</summary>
public sealed class PlaceDialogTests
{
    private static byte[] Small(string from, string to)
    {
        using var bitmap = new SKBitmap(300, 200);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(300, 200), [SKColor.Parse(from), SKColor.Parse(to)], SKShaderTileMode.Clamp) };
        canvas.DrawRect(0, 0, 300, 200, paint);
        canvas.Flush();
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    private static T Open<T>(Window window) where T : Window => window.OwnedWindows.OfType<T>().Single(dialog => dialog.IsVisible);
    private static void Press(Window window, string name) => WindowTests.Press(Buttons(window).First(button => (AutomationProperties.GetName(button) ?? button.Content as string) == name));
    private static void AllIcons(Window window) => Assert.All(window.GetVisualDescendants().OfType<MatIcon>().Where(icon => icon.IsEffectivelyVisible), icon => Assert.True(icon.IsResolved, icon.Icon));

    private static async Task WithPlacesAsync(string language, Func<MainWindow, MatPixelApp, FakePixel, FakeCloud, Task> run)
    {
        await using var app = new TestApp();
        await using var server = new FakePixel();
        await using var cloud = new FakeCloud();
        string[] colours = ["#e4572e", "#ffc857", "#17bebb", "#2e282a", "#1f6fa0", "#76b041"];
        string[] names = ["Strand", "Himmel über Norderney", "Boot", "Plakat Sommerfest", "Wolken", "Leuchtturm"];
        for (var i = 0; i < 6; i++) server.Add(names[i] + ".matpixel", small: Small(colours[i], colours[(i + 1) % 6]));
        var holiday = cloud.Folder("Urlaub");
        cloud.Folder("Arbeit");
        cloud.Folder("2026", holiday);
        cloud.File("Meer.matpixel", holiday);
        var core = app.Core;
        await core.Connections.ConnectAsync("server", server.Address.ToString(), _ => { }, _ => { }, default);
        await core.Connections.ConnectAsync("cloud", cloud.Address.ToString(), _ => { }, _ => { }, default);
        await InWindowAsync(async () =>
        {
            App.UseLanguage(language);
            App.UseTheme("light");
            Browsers.Make = options => new FakeBrowser(options);
            using var updater = new Updater(core);
            var window = new MainWindow(core, updater) { Width = 1360, Height = 860 };
            window.Show();
            await run(window, core, server, cloud);
            window.Quit();
        });
    }

    [Theory]
    [InlineData("de"), InlineData("en")]
    public Task Open_shows_every_place(string language) => WithPlacesAsync(language, async (window, core, server, cloud) =>
    {
        string Say(string german, string english) => language == "de" ? german : english;
        var (pixel, drive) = (core.Connections.All.Single(place => place.Connection.Kind == ConnectionKind.Server).Connection.Id, core.Connections.All.Single(place => place.Connection.Kind == ConnectionKind.Cloud).Connection.Id);
        var asked = window.PickPicturesAsync(false, pixel);
        var dialog = Open<BrowseDialog>(window);
        await Until(() => Tiles(dialog).Count == 6);
        AllIcons(dialog);
        await Shot(dialog, language, "70-open");
        dialog.GetVisualDescendants().OfType<TextBox>().Single(box => box.IsEffectivelyVisible).Text = "wolken";
        await Until(() => Tiles(dialog).Count == 1);
        Press(dialog, "MatCloud");
        await Until(() => Tiles(dialog).Select(tile => tile.TileName).Order().SequenceEqual(["Arbeit", "Urlaub"]));
        WindowTests.Press(Tiles(dialog).Single(tile => tile.TileName == "Urlaub"));
        await Until(() => Tiles(dialog).Select(tile => tile.TileName).Order().SequenceEqual(["2026", "Meer"]));
        await Shot(dialog, language, "71-open-folder");
        WindowTests.Press(Tiles(dialog).Single(tile => tile.TileName == "Meer"));
        Assert.Equal("Meer.matpixel", (await asked).Single().Name);
        Assert.False(dialog.IsVisible);

        // It begins where the last one was, and what is away can be tried again.
        cloud.IsAway = true;
        asked = window.PickPicturesAsync(true, null);
        dialog = Open<BrowseDialog>(window);
        Assert.Equal(Say("Als Ebene einfügen", "Insert as a layer"), dialog.Title);
        await Until(() => Buttons(dialog).Any(button => AutomationProperties.GetName(button) == Say("Noch einmal", "Try again")));
        await Shot(dialog, language, "72-open-away");
        cloud.IsAway = false;
        Press(dialog, Say("Noch einmal", "Try again"));
        await Until(() => Tiles(dialog).Count == 2);

        // The sign-in has ended: the dialog leads to the page that connects again.
        server.EndDevices();
        Press(dialog, server.Name);
        await Until(() => Buttons(dialog).Any(button => AutomationProperties.GetName(button) == Say("Neu verbinden", "Connect again")));
        await Shot(dialog, language, "73-open-signin");
        Press(dialog, Say("Neu verbinden", "Connect again"));
        Assert.Empty(await asked);
        await Until(() => window.Current is ConnectPage);
        Assert.NotEqual(pixel, drive);
    });

    [Theory]
    [InlineData("de"), InlineData("en")]
    public Task Save_as_asks_for_a_name_and_a_place(string language) => WithPlacesAsync(language, async (window, core, server, cloud) =>
    {
        string Say(string german, string english) => language == "de" ? german : english;
        var asked = window.PickPlaceAsync("Strand", false, true);
        var dialog = Open<SaveDialog>(window);
        Press(dialog, "MatCloud");
        await Until(() => Tiles(dialog).Count == 2);
        AllIcons(dialog);
        await Shot(dialog, language, "74-save");
        WindowTests.Press(Tiles(dialog).Single(tile => tile.TileName == "Urlaub"));
        // Only folders: a picture is nothing one can save into.
        await Until(() => Tiles(dialog).Select(tile => tile.TileName).SequenceEqual(["2026"]));
        dialog.KeyTextInput("Abend");
        dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        var file = await asked;
        Assert.Equal("Abend.matpixel", file!.Name);
        Assert.Equal("", file.Stamp);
        Assert.DoesNotContain(cloud.Nodes, node => node.Name == "Abend.matpixel");

        // A server without folders says where it goes; for a link only places that have links.
        asked = window.PickPlaceAsync("Strand", true, false);
        dialog = Open<SaveDialog>(window);
        Press(dialog, server.Name);
        await Shot(dialog, language, "75-save-server");
        Assert.DoesNotContain(Say("Dieser Computer", "This computer"), Texts(dialog));
        Press(dialog, Say("Abbrechen", "Cancel"));
        Assert.Null(await asked);
    });

    [Theory]
    [InlineData("de"), InlineData("en")]
    public Task A_link_is_made_sent_and_ended(string language) => WithPlacesAsync(language, async (window, core, server, _) =>
    {
        string Say(string german, string english) => language == "de" ? german : english;
        var picture = server.Pictures[0];
        var file = (await core.Files.OpenAsync(core.Connections.All.Single(place => place.Connection.Kind == ConnectionKind.Server).Connection.Id, [picture.Key], default)).Single();
        var shared = window.ShareAsync(file.Id);
        var dialog = Open<LinkDialog>(window);
        await Until(() => Buttons(dialog).Any(button => AutomationProperties.GetName(button) == Say("Link erstellen", "Create a link") && button.IsEffectivelyEnabled));
        await Shot(dialog, language, "76-link-none");
        Press(dialog, Say("Link erstellen", "Create a link"));
        await Until(() => picture.Link is { Download: true, Days: null } && dialog.GetVisualDescendants().OfType<TextBox>().Any(box => box.IsEffectivelyVisible && box.Text?.EndsWith(picture.Key, StringComparison.Ordinal) == true));
        AllIcons(dialog);
        await Shot(dialog, language, "77-link");
        dialog.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex = 2;
        await Until(() => picture.Link?.Days == 30);
        await Until(() => dialog.GetVisualDescendants().OfType<ComboBox>().Single().ItemCount == 6);
        dialog.GetVisualDescendants().OfType<TextBox>().Single(box => box.IsEffectivelyVisible && !box.IsReadOnly).Text = "lena@example.com";
        Press(dialog, Say("Senden", "Send"));
        await Until(() => server.Mails.Count == 1 && Texts(dialog).Any(text => text.Contains("lena@example.com", StringComparison.Ordinal)));
        await Shot(dialog, language, "78-link-sent");
        Press(dialog, Say("Link beenden", "End the link"));
        await Until(() => picture.Link is null && Buttons(dialog).Any(button => AutomationProperties.GetName(button) == Say("Link erstellen", "Create a link")));
        Press(dialog, Say("Schließen", "Close"));
        await shared;
    });
}
