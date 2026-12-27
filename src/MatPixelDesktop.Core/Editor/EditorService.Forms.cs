using System.Text.Json;
using MatPixelDesktop.Core.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace MatPixelDesktop.Core.Editor;

/// <summary>The values beside the picture and everything the editor asks for: the window draws them (docs/HOST.md of MatPixel, "A form").</summary>
public sealed partial class EditorService
{
    private sealed record BrowseBody(bool AsLayer, string? Place);
    private sealed record PlaceBody(string? Name, bool Links, bool Computer);
    private sealed record FileBody(string? Id);

    private void MapForms(WebApplication app)
    {
        app.MapPost("/host/native/card", async (HttpContext http) =>
        {
            var card = await http.Request.ReadFromJsonAsync<EditorForm?>(Whole, http.RequestAborted);
            Check(card);
            _host.DrawCard(card);
            return Results.NoContent();
        });
        app.MapPost("/host/native/values", async (HttpContext http) =>
        {
            _host.DrawValues(await http.Request.ReadFromJsonAsync<FormState?>(Whole, http.RequestAborted));
            return Results.NoContent();
        });
        app.MapPost("/host/native/counts", async (HttpContext http) =>
        {
            var counts = await http.Request.ReadFromJsonAsync<FormCounts?>(Whole, http.RequestAborted);
            if (counts?.Heights.Values.Any(heights => heights is not { Count: 256 }) == true) throw new JsonException();
            _host.DrawCounts(counts);
            return Results.NoContent();
        });
        app.MapPost("/host/native/dialogs", async (HttpContext http) =>
        {
            var dialogs = await WholeAsync<FormStack>(http);
            foreach (var form in dialogs.Dialogs) Check(form ?? throw new JsonException());
            _host.Draw(dialogs);
            return Results.NoContent();
        });
        app.MapPost("/host/native/answers", async (HttpContext http) =>
        {
            var answers = await WholeAsync<FormAnswers>(http);
            if (answers.Answers.Contains(null!)) throw new JsonException();
            _host.Draw(answers);
            return Results.NoContent();
        });
        // These wait for a person.
        app.MapPost("/host/dialogs/open", async (HttpContext http) =>
        {
            var body = await BodyAsync<BrowseBody>(http);
            return Answer(await _host.BrowseAsync(body.AsLayer, body.Place));
        });
        app.MapPost("/host/dialogs/save-as", async (HttpContext http) =>
        {
            var body = await BodyAsync<PlaceBody>(http);
            return Answer(await _host.PickPlaceAsync(FileName(body.Name), body.Links, body.Computer));
        });
        app.MapPost("/host/dialogs/link", async (HttpContext http) =>
        {
            await _host.ShareAsync((await BodyAsync<FileBody>(http)).Id ?? throw new JsonException());
            return Results.NoContent();
        });
    }

    private static void Check(EditorForm? form)
    {
        if (form is not null && (form.Fields.Contains(null!) || form.Buttons.Contains(null!))) throw new JsonException();
    }
}
