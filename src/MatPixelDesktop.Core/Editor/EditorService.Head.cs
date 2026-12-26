using System.Text.Json;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace MatPixelDesktop.Core.Editor;

/// <summary>What the window draws of the editor: the head with menus, open pictures and saving, and the tools (docs/HOST.md of MatPixel, "Parts the app draws").</summary>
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

    /// <summary>What somebody does with the tools (<see cref="ToolOrders"/>).</summary>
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
        app.MapPut("/host/native/pictures/{id}", async (string id, HttpContext http) =>
        {
            var png = await PngAsync(http);
            if (png.Length > SmallLimit) throw new HostProblem(HostProblem.Unreadable);
            _host.Draw(id, png);
            return Results.NoContent();
        });
    }

    /// <summary>With everything that belongs to it, or not at all.</summary>
    private static async Task<T> WholeAsync<T>(HttpContext http) => await http.Request.ReadFromJsonAsync<T>(Whole, http.RequestAborted) ?? throw new JsonException();
}
