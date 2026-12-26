using System.Globalization;
using System.Text.Json;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Core.Places;

/// <summary>"My pictures" of a MatPixel server (docs/SERVER.md there): it speaks nearly the words of the editor. Its files have the same name in the list and as a file, and the stamp is their version.</summary>
public sealed class ServerPlace : ILinkPlace
{
    private const string Root = "/api/apps/v1/", Mine = Root + "places/mine/";
    private const long PictureLimit = 4 * 1024 * 1024;
    private readonly PlaceHttp _http;
    private volatile PlaceAbility _ability;

    /// <param name="can">What the server could do last time.</param>
    internal ServerPlace(Uri address, string name, Func<string?> key, IReadOnlyList<string> can)
    {
        _http = new PlaceHttp(address, name, key);
        _ability = AbilityOf(can);
    }

    public PlaceAbility Ability => _ability;
    private static PlaceAbility AbilityOf(IReadOnlyList<string> can) => new(Saves: can.Contains("pictures"), Folders: false, Search: can.Contains("pictures"), Links: can.Contains("links"));

    private sealed record AccountAnswer(string? Name, string? Email);
    private sealed record InfoAnswer(string? Product, IReadOnlyList<string>? Can, AccountAnswer? Account);
    private sealed record PlaceAnswer(string? Page);
    private sealed record FileAnswer(string? Id, string? Name, string? Folder, string? Stamp, long Size, PlaceAnswer? Place);
    private sealed record ItemAnswer(string? Kind, string? Key, string? Name, int? Count, DateTimeOffset? Changed, long? Size, string? Picture);
    private sealed record ListAnswer(IReadOnlyList<PlaceStep>? Way, IReadOnlyList<ItemAnswer>? Items, int Total);

    public async Task<PlaceInfo> CheckAsync(CancellationToken cancellation)
    {
        var info = await _http.GetAsync<InfoAnswer>(Root + "capabilities", cancellation);
        if (info.Product != "MatPixel") throw new HostProblem(HostProblem.Failed, new PlaceAnswerException(200, "not a MatPixel"));
        IReadOnlyList<string> can = info.Can ?? [];
        _ability = AbilityOf(can);
        return new PlaceInfo(info.Account?.Email ?? info.Account?.Name ?? "", can);
    }

    public async Task<PlaceList> ListAsync(PlaceQuery query, CancellationToken cancellation)
    {
        var list = await _http.GetAsync<ListAnswer>($"{Mine}items?folder={Word(query.Folder)}&q={Word(query.Search)}&offset={query.Offset.ToString(CultureInfo.InvariantCulture)}&limit={query.Limit.ToString(CultureInfo.InvariantCulture)}", cancellation);
        return new PlaceList(list.Way ?? [], [.. (list.Items ?? []).Where(item => item.Key is { Length: > 0 }).Select(item => new PlaceItem(item.Key!, item.Name ?? "", item.Kind == "folder", item.Count, item.Changed, item.Size ?? 0, item.Picture))], list.Total);
    }

    public Task<PlacePicture?> PictureAsync(string key, string version, CancellationToken cancellation) => _http.PictureAsync($"{Mine}pictures/{Word(key)}?v={Word(version)}", PictureLimit, cancellation);

    public async Task<IReadOnlyList<PlaceFile>> DescribeAsync(IReadOnlyList<string> keys, CancellationToken cancellation)
    {
        // A list, as docs/HOST.md has it, or one in an object, as the server of MatPixel answers: the page knows both, too.
        var answer = await _http.GetAsync<JsonElement>(HttpMethod.Post, Mine + "open", new { keys }, cancellation);
        if (answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty("files", out var files)) answer = files;
        return [.. _http.Read<List<FileAnswer>>(answer).Select(FileOf)];
    }

    public async Task ReadAsync(string key, Func<PlaceFile, Stream> begin, CancellationToken cancellation)
    {
        using var answer = await _http.SendAsync(HttpMethod.Get, FilePath(key), null, cancellation);
        var name = Header(answer, "X-Name") is { } written ? Uri.UnescapeDataString(written) : "";
        await _http.CopyAsync(answer, begin(new PlaceFile(key, name, "", Header(answer, "X-Stamp") ?? "", answer.Content.Headers.ContentLength ?? -1)), cancellation);
    }

    public async Task<PlaceFile> AnnounceAsync(string name, string? folder, CancellationToken cancellation) => await FileAsync(HttpMethod.Post, Mine + "save-as", new { name, folder }, cancellation);

    public async Task<PlaceFile> WriteAsync(string key, Stream content, long? length, string stamp, CancellationToken cancellation)
    {
        using var answer = await _http.UploadAsync(HttpMethod.Put, FilePath(key), content, length, "application/octet-stream", stamp, cancellation);
        return FileOf(await _http.ReadAsync<FileAnswer>(answer, cancellation));
    }

    public async Task SavePreviewAsync(string key, byte[] png, CancellationToken cancellation) => await PutAsync(FilePath(key) + "/preview", png, "image/png", cancellation);
    public async Task SaveViewAsync(string key, byte[] picture, string contentType, CancellationToken cancellation) => await PutAsync(FilePath(key) + "/view", picture, contentType, cancellation);

    private async Task PutAsync(string path, byte[] content, string contentType, CancellationToken cancellation) =>
        (await _http.UploadAsync(HttpMethod.Put, path, new MemoryStream(content), content.Length, contentType, null, cancellation)).Dispose();

    public Task<PlaceLink?> LinkAsync(string key, CancellationToken cancellation) => _http.ReadAsync<PlaceLink>(HttpMethod.Get, FilePath(key) + "/link", null, cancellation);
    public async Task<PlaceLink> SaveLinkAsync(string key, bool isDownload, int? days, CancellationToken cancellation) =>
        await _http.ReadAsync<PlaceLink>(HttpMethod.Put, FilePath(key) + "/link", new { download = isDownload, days }, cancellation) ?? throw new HostProblem(HostProblem.Failed);
    public Task DeleteLinkAsync(string key, CancellationToken cancellation) => _http.DoAsync(HttpMethod.Delete, FilePath(key) + "/link", null, cancellation);
    public Task MailLinkAsync(string key, string to, string text, CancellationToken cancellation) => _http.DoAsync(HttpMethod.Post, FilePath(key) + "/link/mail", new { to, text }, cancellation);

    public Task SignOutAsync(CancellationToken cancellation) => _http.DoAsync(HttpMethod.Post, Root + "device/logout", new { }, cancellation);

    public void Dispose() => _http.Dispose();

    private async Task<PlaceFile> FileAsync(HttpMethod method, string path, object body, CancellationToken cancellation) => FileOf(await _http.ReadAsync<FileAnswer>(method, path, body, cancellation));

    private PlaceFile FileOf(FileAnswer? file) => file?.Id is { Length: > 0 } id
        ? new PlaceFile(id, file.Name ?? "", file.Folder ?? "", file.Stamp ?? "", file.Size, PageOf(file.Place?.Page))
        : throw new HostProblem(HostProblem.Failed, new PlaceAnswerException(200, "a file without a name"));

    /// <summary>The page at the address the person has connected: the server may know itself under another one.</summary>
    private string? PageOf(string? page) => Uri.TryCreate(_http.Address, page, out var uri) && page is { Length: > 0 } ? new Uri(_http.Address, uri.PathAndQuery + uri.Fragment).AbsoluteUri : null;

    private static string FilePath(string key) => $"{Root}files/{Word(key)}";
    private static string Word(string value) => Uri.EscapeDataString(value);
    private static string? Header(HttpResponseMessage answer, string name) => answer.Headers.TryGetValues(name, out var values) ? values.First() : null;
}
