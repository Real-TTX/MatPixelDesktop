using System.Globalization;
using System.Text;
using System.Text.Json;
using MatCloud.Contract;
using MatCloud.Contract.Drive;
using MatPixelDesktop.Core.Imaging;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Core.Places;

/// <summary>
/// The Drive of an account of MatCloud (docs/DRIVE.md there): folders and the pictures in them, everything else stays out of sight. The stamp of a file is its ETag, so MatCloud itself notices that
/// somebody else has saved. The general sync goes through here too (<see cref="CloudSync"/>).
/// </summary>
/// <remarks>The key of a file is its number there. A picture that is only announced has "new~folder~name", and a word of its own.</remarks>
public sealed class CloudPlace : IPlace
{
    /// <summary>What <see cref="PlaceInfo.Can"/> says when the account has a Drive for MatPixel.</summary>
    private const string Drive = "drive";
    private const string New = "new";
    /// <summary>So much of one folder is looked through for pictures.</summary>
    private const int MostPages = 20;

    private readonly PlaceHttp _http;
    private readonly Lazy<MatCloudClient> _client;
    private readonly SemaphoreSlim _gate = new(1);
    private volatile PlaceAbility _ability;
    /// <summary>What was listed last: the next page is out of the same list.</summary>
    private (string Folder, string Search, IReadOnlyList<PlaceStep> Way, IReadOnlyList<PlaceItem> Items)? _shown;

    /// <param name="can">What the server could do last time.</param>
    internal CloudPlace(Uri address, string name, Func<string?> key, IReadOnlyList<string> can)
    {
        var secret = new Lazy<string?>(key);
        _http = new PlaceHttp(address, name, () => secret.Value) { Header = (CloudContract.ProtocolHeader, CloudContract.ProtocolVersion.ToString(CultureInfo.InvariantCulture)) };
        _client = new Lazy<MatCloudClient>(() => ClientOf(PlaceAddress.TextOf(address), secret.Value is { Length: > 0 } token ? token : throw new HostProblem(HostProblem.SignIn, place: name)));
        _ability = AbilityOf(can);
    }

    internal static MatCloudClient ClientOf(string address, string? token) => new(address, token, PlaceHttp.UserAgent, PlaceHttp.NewHandler());

    public PlaceAbility Ability => _ability;
    private static PlaceAbility AbilityOf(IReadOnlyList<string> can) => new(Saves: can.Contains(Drive), Folders: true, Search: true, Links: false);

    /// <summary>The one way to MatCloud: what goes wrong is told in the words of the editor.</summary>
    internal async Task<T> AskAsync<T>(Func<MatCloudClient, Task<T>> work, CancellationToken cancellation)
    {
        try
        {
            // On a Mac the first look at the key starts a program.
            var client = _client.IsValueCreated ? _client.Value : await Task.Run(() => _client.Value, cancellation);
            return await work(client);
        }
        catch (DriveConflictException exception) { throw new HostProblem(HostProblem.Changed, exception); }
        catch (CloudException exception) { throw new HostProblem(PlaceHttp.CodeOf((int)exception.StatusCode), new PlaceAnswerException((int)exception.StatusCode, exception.Message)); }
        catch (JsonException exception) { throw new HostProblem(HostProblem.Failed, exception); }
        catch (ObjectDisposedException exception) { throw new HostProblem(HostProblem.Gone, exception); }
        catch (OperationCanceledException exception) when (!cancellation.IsCancellationRequested) { throw new HostProblem(HostProblem.Away, exception); }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            cancellation.ThrowIfCancellationRequested();
            throw new HostProblem(HostProblem.Away, exception);
        }
    }

    // ---------------------------------------------------------------------------------------- the connection

    public async Task<PlaceInfo> CheckAsync(CancellationToken cancellation)
    {
        var account = await AskAsync(client => client.GetAccountAsync(cancellation), cancellation);
        IReadOnlyList<string> can = [Drive];
        try { await AskAsync(client => client.GetDriveQuotaAsync(cancellation), cancellation); }
        // The Drive is switched off there, or this MatCloud does not know MatPixel in it yet.
        catch (HostProblem problem) when (problem.Code is HostProblem.Denied or HostProblem.Gone) { can = []; }
        _ability = AbilityOf(can);
        return new PlaceInfo(account.UserName, can);
    }

    public async Task SignOutAsync(CancellationToken cancellation) => await AskAsync(async client =>
    {
        await client.LogoutAsync(cancellation);
        return true;
    }, cancellation);

    public void Dispose()
    {
        _http.Dispose();
        if (_client.IsValueCreated) _client.Value.Dispose();
    }

    // ---------------------------------------------------------------------------------------- what is there

    public async Task<PlaceList> ListAsync(PlaceQuery query, CancellationToken cancellation)
    {
        await _gate.WaitAsync(cancellation);
        try
        {
            if (query.Offset == 0 || _shown is not { } shown || shown.Folder != query.Folder || shown.Search != query.Search)
            {
                var (way, items) = query.Search.Length > 0 ? ([], await SearchAsync(query.Search, cancellation)) : await FolderAsync(query.Folder.Length > 0 ? NumberOf(query.Folder) : null, cancellation);
                shown = (query.Folder, query.Search, way, Sorted(items));
                _shown = shown;
            }
            return new PlaceList(shown.Way, [.. shown.Items.Skip(query.Offset).Take(query.Limit)], shown.Items.Count);
        }
        finally { _gate.Release(); }
    }

    private async Task<(IReadOnlyList<PlaceStep> Way, List<DriveItem> Items)> FolderAsync(long? folder, CancellationToken cancellation)
    {
        var way = new List<PlaceStep>();
        var items = new List<DriveItem>();
        for (var page = 0; page < MostPages; page++)
        {
            var list = await AskAsync(client => client.ListDriveFolderAsync(folder, cancellation, DriveSort.Modified, descending: true, items.Count, DriveContract.MaxPageSize), cancellation);
            if (page == 0)
            {
                way.AddRange(list.Ancestors.Select(step => new PlaceStep(KeyOf(step.Id), step.Name)));
                if (list.Folder is { } itself && way.LastOrDefault()?.Key != KeyOf(itself.Id)) way.Add(new PlaceStep(KeyOf(itself.Id), itself.Name));
            }
            items.AddRange(list.Items);
            if (list.Items.Count == 0 || items.Count >= list.Total) break;
        }
        return (way, items);
    }

    private async Task<List<DriveItem>> SearchAsync(string text, CancellationToken cancellation)
    {
        var items = new List<DriveItem>();
        for (var page = 0; page < MostPages; page++)
        {
            var list = await AskAsync(client => client.SearchDriveAsync(text, cancellation, items.Count, DriveContract.MaxPageSize), cancellation);
            items.AddRange(list.Items);
            if (list.Items.Count == 0 || items.Count >= list.Total) break;
        }
        return items;
    }

    /// <summary>Folders by their names, then the pictures with the newest first.</summary>
    private static IReadOnlyList<PlaceItem> Sorted(IReadOnlyList<DriveItem> items) =>
    [
        .. items.Where(item => item.Kind == DriveItemKind.Folder && !item.IsTrashed).OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).Select(item => new PlaceItem(KeyOf(item.Id), item.Name, true)),
        .. items.Where(item => item.Kind == DriveItemKind.File && !item.IsTrashed && PictureTypes.IsPicture(item.Name)).OrderByDescending(item => item.ModifiedAt)
            .Select(item => new PlaceItem(KeyOf(item.Id), item.Name, false, Changed: item.ModifiedAt, Size: item.Size) { Stamp = item.ETag ?? "" })
    ];

    /// <summary>The Drive has none; the ones the editor has made on this computer stand in (<see cref="FileStore"/>).</summary>
    public Task<PlacePicture?> PictureAsync(string key, string version, CancellationToken cancellation) => Task.FromResult<PlacePicture?>(null);

    // ---------------------------------------------------------------------------------------- a file

    public async Task<IReadOnlyList<PlaceFile>> DescribeAsync(IReadOnlyList<string> keys, CancellationToken cancellation)
    {
        var files = new List<PlaceFile>();
        foreach (var key in keys) files.Add(FileOf(await AskAsync(client => client.GetDriveItemAsync(NumberOf(key), cancellation), cancellation)));
        return files;
    }

    public async Task ReadAsync(string key, Func<PlaceFile, Stream> begin, CancellationToken cancellation)
    {
        var file = (await DescribeAsync([key], cancellation))[0];
        // Not through the client of the contract: it gives up after some minutes however much still comes, and it says only at the end which version it was.
        using var answer = await _http.SendAsync(HttpMethod.Get, DriveContract.Content(NumberOf(key)), null, cancellation);
        await _http.CopyAsync(answer, begin(file with { Stamp = answer.Headers.ETag?.ToString() ?? file.Stamp, Size = answer.Content.Headers.ContentLength ?? -1 }), cancellation);
    }

    public async Task<PlaceFile> AnnounceAsync(string name, string? folder, CancellationToken cancellation)
    {
        var title = "";
        if (folder is not null)
        {
            var item = await AskAsync(client => client.GetDriveItemAsync(NumberOf(folder), cancellation), cancellation);
            if (item.Kind != DriveItemKind.Folder || item.IsTrashed) throw new HostProblem(HostProblem.Gone);
            title = item.Name;
        }
        var file = name + PictureTypes.Own;
        return new PlaceFile($"{New}~{folder}~{Convert.ToBase64String(Encoding.UTF8.GetBytes(file)).TrimEnd('=').Replace('+', '-').Replace('/', '_')}~{Guid.NewGuid():N}", file, title, "", 0);
    }

    public async Task<PlaceFile> WriteAsync(string key, Stream content, long? length, string stamp, CancellationToken cancellation)
    {
        if (key.Split('~') is [New, var folder, var name, _])
            return FileOf(await AskAsync(client => client.UploadDriveFileAsync(folder.Length > 0 ? NumberOf(folder) : null, Encoding.UTF8.GetString(Convert.FromBase64String(name.Replace('-', '+').Replace('_', '/').PadRight((name.Length + 3) / 4 * 4, '='))),
                content, DriveNameConflict.Rename, cancellation), cancellation));
        // It was announced and is written: whoever still has no stamp does not know it.
        if (stamp.Length == 0) throw new HostProblem(HostProblem.Changed);
        return FileOf(await AskAsync(client => client.SaveDriveFileAsync(NumberOf(key), content, stamp == "*" ? DriveContract.AnyVersion : stamp, cancellation), cancellation));
    }

    public Task SavePreviewAsync(string key, byte[] png, CancellationToken cancellation) => Task.CompletedTask;

    private PlaceFile FileOf(DriveItem item) => item.Kind == DriveItemKind.File && !item.IsTrashed
        ? new PlaceFile(KeyOf(item.Id), item.Name, item.Ancestors?.LastOrDefault()?.Name ?? item.Location.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "", item.ETag ?? "", item.Size, PageOf(item.WebUrl))
        : throw new HostProblem(HostProblem.Gone);

    /// <summary>The page at the address the person has connected: MatCloud has several.</summary>
    private string? PageOf(string? page) => page is { Length: > 0 } && Uri.TryCreate(_http.Address, page, out var uri) ? new Uri(_http.Address, uri.PathAndQuery + uri.Fragment).AbsoluteUri : null;

    private static string KeyOf(long id) => id.ToString(CultureInfo.InvariantCulture);
    private static long NumberOf(string key) => long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : throw new HostProblem(HostProblem.Gone);
}
