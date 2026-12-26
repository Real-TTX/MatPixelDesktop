using System.Text.Json;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace MatPixelDesktop.Core.Editor;

/// <summary>The head of the editor, which the window draws: menus, open pictures, saving (docs/HOST.md of MatPixel, "Parts the app draws").</summary>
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
    private void TellNow(string name, object data)
    {
        lock (_gate) _line?.Writer.TryWrite((name, JsonSerializer.Serialize(data, Json)));
    }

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
