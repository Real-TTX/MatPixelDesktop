using System.Text.Json;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Places;

// EditorHost <data folder>: prints the address to enter and one line for everything the editor asks of the program. Ends with its input. The lines it takes:
//   open <file>|<file> …   new   paste   theme light|dark|system   close       what the program tells the page; an order of MatPhoto (order.mpedit) is a file like the others
//   run <command>   choose <picture>   shut <picture>                         what somebody chooses in the head of the window
//   tool <id>   set <tool> <key> <value as JSON>                              what somebody does with the tools
//   paint fore|back <colour>   layer <id> <act>   move <id> <to> <where>   mix <id> <key> <value as JSON>   step <index>   small <name> …      and with colour, layers and history
//   value <form> <key> <value as JSON>   press <form> <button>                 what somebody does in the values beside the picture and in a dialog
//   take <words>   put   unlink                                               what the next dialog with places gives: the picture of the first connection with these words, a place there; the end of the link
//   pick <file>|<file> …   save <file>   clipboard <png>                        what the next dialog and the clipboard give
//   connect server|cloud|photo <address>   disconnect                           the connections: prints CODE <code> <page to allow it>, then CONNECTED <account>
Console.OutputEncoding = System.Text.Encoding.UTF8;
// The checks look for German words, also on a computer that speaks English.
CoreLanguage.IsGerman = true;
var folder = Path.GetFullPath(args.Length > 0 ? args[0] : throw new ArgumentException("EditorHost <data folder>"));
Directory.CreateDirectory(folder);
await using var app = new MatPixelApp(new AppPaths(folder) { IsSeparate = true }, "test");
var host = new ConsoleHost(app);
await app.StartEditorAsync(host);
var orders = new ToolOrders(app.Editor.Order);
Console.WriteLine($"ENTER {app.Editor.Address}");
Console.WriteLine($"WEB {app.Web.Folder ?? "packed"}");
using var input = new StreamReader(Console.OpenStandardInput(), new System.Text.UTF8Encoding(false));
while (await input.ReadLineAsync() is { } line)
{
    var (word, rest) = line.IndexOf(' ') is > 0 and var at ? (line[..at], line[(at + 1)..]) : (line, "");
    try { await RunAsync(word, rest); }
    catch (Exception exception) { Console.WriteLine($"REFUSED {exception.Message}"); }
}

async Task RunAsync(string word, string rest)
{
    switch (word)
    {
        case "open": app.Editor.Open(await Task.WhenAll(rest.Split('|').Select(file => app.Files.OpenAsync(file)))); break;
        case "new": app.Editor.New(); break;
        case "paste": app.Editor.Paste(); break;
        case "run": app.Editor.Run(rest); break;
        case "choose": app.Editor.Choose(rest); break;
        case "shut": app.Editor.ClosePicture(rest); break;
        case "tool": orders.Choose(rest); break;
        case "set" when rest.Split(' ', 3) is [var tool, var key, var value]: orders.Set(tool, key, JsonSerializer.Deserialize<JsonElement>(value)); break;
        case "layer" when rest.Split(' ') is [var id, var act]: orders.Layer(id, act); break;
        case "move" when rest.Split(' ') is [var id, var to, var where]: orders.Move(id, to, where); break;
        case "paint" when rest.Split(' ') is [var id, var colour]: orders.Paint(id, colour); break;
        case "mix" when rest.Split(' ', 3) is [var id, var key, var value]: orders.Mix(id, key, JsonSerializer.Deserialize<JsonElement>(value)); break;
        case "step": orders.Step(int.Parse(rest, System.Globalization.CultureInfo.InvariantCulture)); break;
        case "small": orders.Ask(rest.Split(' ')); break;
        case "value" when rest.Split(' ', 3) is [var form, var key, var value]: orders.Fill(form, key, JsonSerializer.Deserialize<JsonElement>(value)); break;
        case "press" when rest.Split(' ') is [var form, var button]: orders.PressIn(form, button); break;
        case "take": host.ToTake = rest; break;
        case "put": host.IsPut = true; break;
        case "unlink": await host.EndLinkAsync(); break;
        case "theme": app.Editor.Theme = rest; break;
        case "close": Console.WriteLine($"CLOSED {await app.Editor.CloseAsync(TimeSpan.FromSeconds(10))}"); break;
        case "pick": host.ToOpen = rest.Split('|'); break;
        case "save": host.ToSave = rest; break;
        case "connect": _ = ConnectAsync(rest.Split(' ')); break;
        case "disconnect":
            foreach (var status in app.Connections.All) await app.Connections.DisconnectAsync(status.Connection.Id);
            Console.WriteLine("DISCONNECTED -");
            break;
        case "clipboard": host.Clipboard = await File.ReadAllBytesAsync(rest); break;
        default: Console.WriteLine($"REFUSED {word}"); break;
    }
}

// Not waited for: the other lines go on while somebody allows it in the browser.
async Task ConnectAsync(string[] words)
{
    try
    {
        var connection = await app.Connections.ConnectAsync(words[0], words[1], code => Console.WriteLine($"CODE {code.Code} {code.Page}"), _ => { }, CancellationToken.None);
        Console.WriteLine($"CONNECTED {connection.Account}");
    }
    catch (Exception exception) { Console.WriteLine($"REFUSED {exception.Message}"); }
}

internal sealed class ConsoleHost(MatPixelApp app) : IEditorHost
{
    public IReadOnlyList<string> ToOpen { get; set; } = [];
    public string? ToSave { get; set; }
    public byte[]? Clipboard { get; set; }
    /// <summary>Words of a picture in the first connection; null for <see cref="ToOpen"/>.</summary>
    public string? ToTake { get; set; }
    /// <summary>The next new file goes to the first connection.</summary>
    public bool IsPut { get; set; }
    private string _shared = "";

    public Task<IReadOnlyList<string>> PickToOpenAsync(bool isLayer)
    {
        Console.WriteLine($"PICK {(isLayer ? "layer" : "open")}");
        return Task.FromResult(ToOpen);
    }

    public Task<string?> PickToSaveAsync(string name, string type)
    {
        Console.WriteLine($"SAVE {type} {name}");
        return Task.FromResult(ToSave);
    }

    public Task<byte[]?> ReadClipboardAsync() => Task.FromResult(Clipboard);

    public Task WriteClipboardAsync(byte[] png)
    {
        Clipboard = png;
        Console.WriteLine($"CLIPBOARD {png.Length}");
        return Task.CompletedTask;
    }

    public void Report(EditorState state) => Console.WriteLine("STATE " + JsonSerializer.Serialize(state));
    public void Show(HostPage page) => Console.WriteLine($"SHOW {page}");
    public void Draw(HeadMenus menus) => Console.WriteLine("MENUS " + JsonSerializer.Serialize(menus));
    public void Draw(HeadState state) => Console.WriteLine("HEAD " + JsonSerializer.Serialize(state));
    public void Draw(ToolSet tools) => Console.WriteLine("TOOLS " + JsonSerializer.Serialize(tools));
    public void Draw(ToolState state) => Console.WriteLine("TOOL " + JsonSerializer.Serialize(state));
    public void Draw(string picture, byte[] png) => Console.WriteLine($"SMALL {picture} {png.Length}");
    public void Draw(SideSet side) => Console.WriteLine("SIDE " + JsonSerializer.Serialize(side));
    public void DrawLayers(LayerState? layers) => Console.WriteLine("LAYERS " + JsonSerializer.Serialize(layers));
    public void Draw(HistoryState history) => Console.WriteLine("HISTORY " + JsonSerializer.Serialize(history));
    public void Draw(Palette palette) => Console.WriteLine("PALETTE " + JsonSerializer.Serialize(palette));
    public void DrawSmall(string name, byte[] png) => Console.WriteLine($"LAYER {name} {png.Length}");
    public void DrawCard(EditorForm? card) => Console.WriteLine("CARD " + JsonSerializer.Serialize(card));
    public void DrawValues(FormState? values) => Console.WriteLine("VALUES " + JsonSerializer.Serialize(values));
    public void DrawCounts(FormCounts? counts) => Console.WriteLine("COUNTS " + JsonSerializer.Serialize(counts));
    public void Draw(FormStack dialogs) => Console.WriteLine("DIALOGS " + JsonSerializer.Serialize(dialogs));
    public void Draw(FormAnswers answers) => Console.WriteLine("ANSWERS " + JsonSerializer.Serialize(answers));

    public async Task<IReadOnlyList<PictureFile>> BrowseAsync(bool isLayer, string? place)
    {
        Console.WriteLine($"BROWSE {(isLayer ? "layer" : "open")} {place}");
        if (ToTake is not { } words) return await Task.WhenAll(ToOpen.Select(file => app.Files.OpenAsync(file)));
        var there = app.Connections.All[0].Connection.Id;
        var list = await app.Files.ListAsync(there, new PlaceQuery("", words, 0, 60), CancellationToken.None);
        Console.WriteLine($"FOUND {list.Items.Count} {(await app.Files.PictureAsync(there, list.Items[0].Key, list.Items[0].Picture ?? "", CancellationToken.None))?.Content.Length}");
        return await app.Files.OpenAsync(there, [list.Items[0].Key], CancellationToken.None);
    }

    public async Task<PictureFile?> PickPlaceAsync(string name, bool isForLink, bool hasComputer)
    {
        Console.WriteLine($"SAVE matpixel {name}");
        return IsPut ? await app.Files.AnnounceAsync(app.Connections.All[0].Connection.Id, name, null, CancellationToken.None) : ToSave is { } path ? await app.Files.DescribeNewAsync(path) : null;
    }

    public async Task ShareAsync(string file)
    {
        _shared = file;
        Console.WriteLine("LINK " + (await app.Files.AskAsync(file, (place, key) => place.SaveLinkAsync(key, true, 7, CancellationToken.None))).Url);
    }

    public async Task EndLinkAsync()
    {
        await app.Files.AskAsync(_shared, async (place, key) =>
        {
            await place.DeleteLinkAsync(key, CancellationToken.None);
            return true;
        });
        Console.WriteLine("UNLINKED -");
    }

    public void Visit(Uri page) => Console.WriteLine($"VISIT {page.AbsoluteUri}");
}
