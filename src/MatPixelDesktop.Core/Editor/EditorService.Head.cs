using System.Text.Json;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace MatPixelDesktop.Core.Editor;

/// <summary>What the window draws of the editor: the head with menus, open pictures and saving, the tools, and colour, layers and history (docs/HOST.md of MatPixel, "Parts the app draws").</summary>
public sealed partial class EditorService
{
    private const int SmallLimit = 256 * 1024;
    private static readonly JsonSerializerOptions Whole = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true };

    /// <summary>Runs an entry of a menu or a command in the editor.</summary>
    public void Run(string id) => TellNow("run", new { id });

    /// <summary>Shows an open picture.</summary>
    public void Choose(string picture) => TellNow("picture", new { id = picture, close = false });

    /// <summary>Closes one; the editor asks when something would be lost.</summary>
    public void ClosePicture(string picture) => TellNow("picture", new { id = picture, close = true });

    /// <summary>A click counts for the page that is there. One that comes later knows nothing of it.</summary>
    /// <returns>False when nobody listens.</returns>
    private bool TellNow(string name, object data)
    {
        lock (_gate) return _line?.Writer.TryWrite((name, JsonSerializer.Serialize(data, Json))) == true;
    }

    /// <summary>What somebody does with the tools and in the right column (<see cref="ToolOrders"/>).</summary>
    public bool Order(string name, object data) => TellNow(name, data);

    private void MapHead(WebApplication app)
    {
        app.MapPost("/host/native/menus", async (HttpContext http) =>
        {
            var menus = await WholeAsync<HeadMenus>(http);
            if (menus.Menus.Any(menu => menu is null || menu.Items.Contains(null!))) throw new JsonException();
            _host.Draw(menus);
            return Results.NoContent();
        });
        app.MapPost("/host/native/head", async (HttpContext http) =>
        {
            var state = await WholeAsync<HeadState>(http);
            if (state.Pictures.Contains(null!)) throw new JsonException();
            _host.Draw(state);
            return Results.NoContent();
        });
        app.MapPost("/host/native/tools", async (HttpContext http) =>
        {
            var tools = await WholeAsync<ToolSet>(http);
            if (tools.Tools.Any(tool => tool is null || tool.Options.Contains(null!))) throw new JsonException();
            _host.Draw(tools);
            return Results.NoContent();
        });
        app.MapPost("/host/native/tool", async (HttpContext http) =>
        {
            var state = await WholeAsync<ToolState>(http);
            if (state.Colours.Contains(null!) || state.Panels.Contains(null!)) throw new JsonException();
            _host.Draw(state);
            return Results.NoContent();
        });
        app.MapPost("/host/native/side", async (HttpContext http) =>
        {
            var side = await WholeAsync<SideSet>(http);
            Check(side.Layers.Concat(side.History));
            if (side.Blends.Contains(null!)) throw new JsonException();
            _host.Draw(side);
            return Results.NoContent();
        });
        app.MapPost("/host/native/layers", async (HttpContext http) =>
        {
            var layers = await http.Request.ReadFromJsonAsync<LayerState?>(Whole, http.RequestAborted);
            if (layers is not null)
            {
                Check(layers.Menu);
                if (layers.Rows.Any(row => row is not { Depth: >= 0 }) || !double.IsFinite(layers.Opacity)) throw new JsonException();
            }
            _host.DrawLayers(layers);
            return Results.NoContent();
        });
        app.MapPost("/host/native/history", async (HttpContext http) =>
        {
            var history = await WholeAsync<HistoryState>(http);
            if (history.Steps.Contains(null!)) throw new JsonException();
            _host.Draw(history);
            return Results.NoContent();
        });
        app.MapPost("/host/native/palette", async (HttpContext http) =>
        {
            var palette = await WholeAsync<Palette>(http);
            if (palette.Colours.Contains(null!)) throw new JsonException();
            _host.Draw(palette);
            return Results.NoContent();
        });
        app.MapPut("/host/native/pictures/{id}", async (string id, HttpContext http) =>
        {
            _host.Draw(id, await SmallAsync(http));
            return Results.NoContent();
        });
        app.MapPut("/host/native/small/{name}", async (string name, HttpContext http) =>
        {
            _host.DrawSmall(name, await SmallAsync(http));
            return Results.NoContent();
        });
    }

    private static async Task<byte[]> SmallAsync(HttpContext http)
    {
        var png = await PngAsync(http);
        return png.Length <= SmallLimit ? png : throw new HostProblem(HostProblem.Unreadable);
    }

    private static void Check(IEnumerable<HeadItem> items)
    {
        if (items.Any(item => item is null || item.Items?.Contains(null!) == true)) throw new JsonException();
    }

    /// <summary>With everything that belongs to it, or not at all.</summary>
    private static async Task<T> WholeAsync<T>(HttpContext http) => await http.Request.ReadFromJsonAsync<T>(Whole, http.RequestAborted) ?? throw new JsonException();
}
