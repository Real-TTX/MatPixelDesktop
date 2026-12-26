using System.Text.Json;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Core.Storage;

/// <summary>
/// The order of another program on this computer (docs/EDIT.md of MatPixel): a folder with the photo and a file that says what is to be done. The finished copy is put beside them. What stands in
/// the file may come from anybody: its names are names inside the folder, never a way out of it.
/// </summary>
internal sealed record PhotoOrder(string Photo, KnownEdit Edit)
{
    private const string Ending = ".mpedit", Result = "result", Answer = "result.json";
    private const int Version = 1, Limit = 64 * 1024, LongestName = 200;
    private static readonly char[] NoName = ['/', '\\', ':', .. Path.GetInvalidFileNameChars()];

    private sealed record Written(int Version, string? App, string? Photo, string? FileName, string? Title, string? Place, IReadOnlyList<string>? Saves);

    public static bool IsOrder(string path) => Path.GetExtension(path).Equals(Ending, StringComparison.OrdinalIgnoreCase);

    /// <exception cref="HostProblem">When it is not there or not an order.</exception>
    public static PhotoOrder Read(string path)
    {
        Written? order;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > Limit) throw new HostProblem(HostProblem.Unreadable);
            order = JsonSerializer.Deserialize<Written>(stream, JsonSerializerOptions.Web);
        }
        catch (JsonException exception) { throw new HostProblem(HostProblem.Unreadable, exception); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { throw HostProblem.From(exception, path); }
        if (order is not { Version: Version, Photo: { } photo } || !IsName(photo) || Path.GetExtension(photo).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg")) throw new HostProblem(HostProblem.Unreadable);
        // A link could lead anywhere.
        var file = new FileInfo(Path.Combine(Path.GetDirectoryName(path)!, photo));
        if (file.LinkTarget is not null) throw new HostProblem(HostProblem.Unreadable);
        IReadOnlyList<string> saves = [.. (order.Saves ?? ["jpg", "png"]).Where(type => type is "jpg" or "png").Distinct()];
        if (saves.Count == 0) throw new HostProblem(HostProblem.Unreadable);
        var name = IsName(order.FileName) ? Path.GetFileNameWithoutExtension(order.FileName!) : Path.GetFileNameWithoutExtension(photo);
        return new PhotoOrder(file.FullName, new KnownEdit(Text(order.App, "MatPhoto"), Text(order.Title, name), Text(order.Place, ""), saves, null)
        {
            // The page looks at the ending: the one of the file that is there, not of the raw picture it was made of.
            Name = name + file.Extension.ToLowerInvariant()
        });
    }

    private static bool IsName(string? name) => name is { Length: > 0 and <= LongestName } && name.Trim('.', ' ').Length > 0 && name.IndexOfAny(NoName) < 0;

    private static string Text(string? text, string other) => text?.Trim() is { Length: > 0 } some ? some[..Math.Min(some.Length, LongestName)] : other;

    /// <summary>Puts the finished copy beside the photo and says so in a second file; each of them is there as a whole or not at all.</summary>
    /// <param name="type">"jpg" or "png".</param>
    public static async Task AnswerAsync(string photo, string type, Func<Stream, Task> write, DateTimeOffset now, CancellationToken cancellation)
    {
        var (folder, name) = (Path.GetDirectoryName(photo)!, $"{Result}.{type}");
        await FileStore.PlaceAsync(Path.Combine(folder, name), write, cancellation);
        await FileStore.PlaceAsync(Path.Combine(folder, Answer), stream => JsonSerializer.SerializeAsync(stream, new { file = name, at = now.UtcDateTime }, JsonSerializerOptions.Web, CancellationToken.None), CancellationToken.None);
    }
}
