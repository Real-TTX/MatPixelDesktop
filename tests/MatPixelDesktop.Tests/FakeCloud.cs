using System.Globalization;
using MatCloud.Contract;
using MatCloud.Contract.Drive;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace MatPixelDesktop.Tests;

/// <summary>A MatCloud: the sign-in, the Drive and the general sync as its contract has them, as far as MatPixel needs them.</summary>
internal sealed class FakeCloud : FakeServer
{
    internal sealed class Node(long id, long? parent, string name, bool isFolder)
    {
        public long Id { get; } = id;
        public long? Parent { get; } = parent;
        public string Name { get; set; } = name;
        public bool IsFolder { get; } = isFolder;
        public byte[] Content { get; set; } = [];
        public int Version { get; set; } = 1;
        public bool IsTrashed { get; set; }
        public DateTimeOffset Modified { get; set; }
    }

    private sealed class Upload(DriveUploadRequest request)
    {
        public DriveUploadRequest Request { get; } = request;
        public MemoryStream Content { get; } = new();
    }

    private long _next = 10;
    private long _revision;
    private readonly Dictionary<Guid, Upload> _uploads = [];
    private readonly Dictionary<(string, string), SyncItemDto> _items = [];

    public List<Node> Nodes { get; } = [];
    public string Account { get; set; } = "lena@example.com";
    /// <summary>The app the device has signed in as.</summary>
    public string App { get; private set; } = "";
    public string Platform { get; private set; } = "";
    /// <summary>A MatCloud from before MatPixel.</summary>
    public bool IsOld { get; set; }
    public bool HasDrive { get; set; } = true;
    public bool IsFull { get; set; }
    /// <summary>The sign-in MatLauncher has left; good for one time.</summary>
    public string? Left { get; set; }
    public long Revision => _revision;
    public IReadOnlyList<SyncItemDto> Synced { get { lock (_items) return [.. _items.Values]; } }

    public Node Folder(string name, Node? parent = null) => Add(new Node(++_next, parent?.Id, name, true));
    public Node File(string name, Node? parent = null, byte[]? content = null) => Add(new Node(++_next, parent?.Id, name, false) { Content = content ?? [1, 2, 3], Modified = new DateTimeOffset(2026, 7, 14, 10, 0, 0, TimeSpan.Zero).AddMinutes(-_next) });

    private Node Add(Node node)
    {
        lock (Nodes) Nodes.Add(node);
        return node;
    }

    /// <summary>Another computer of the account saves something.</summary>
    public void Put(string collection, string key, string? data, DateTimeOffset at)
    {
        lock (_items) _items[(collection, key)] = new SyncItemDto { Collection = collection, Key = key, Data = data, IsDeleted = data is null, UpdatedAt = at, Revision = ++_revision, Source = "MAC" };
    }

    private Node? Find(long id) { lock (Nodes) return Nodes.FirstOrDefault(node => node.Id == id); }
    private static string TagOf(Node node) => $"\"{node.Id}-{node.Version}\"";

    private IEnumerable<Node> Above(Node node)
    {
        for (var up = node.Parent; up is { } id; up = Find(id)!.Parent) yield return Find(id)!;
    }

    private DriveItem ItemOf(Node node, bool isWhole = false) => new()
    {
        Id = node.Id, ParentId = node.Parent, Kind = node.IsFolder ? DriveItemKind.Folder : DriveItemKind.File, Name = node.Name, Size = node.Content.Length, ETag = node.IsFolder ? null : TagOf(node),
        CreatedAt = node.Modified, ModifiedAt = node.Modified, IsTrashed = node.IsTrashed, Location = "/" + string.Join('/', Above(node).Reverse().Select(step => step.Name)),
        Ancestors = isWhole ? [.. Above(node).Reverse().Select(step => new DriveCrumb(step.Id, step.Name))] : null, WebUrl = isWhole ? $"https://inside.example/Drive/File/{node.Id}" : null
    };

    private static IResult Json(object value, int status = 200) => Results.Json(value, CloudContract.Json, statusCode: status);
    private static IResult Error(int status, string message, string? field = null) => Json(new ApiError(message, field), status);

    protected override void MapSignIn(WebApplication app)
    {
        app.MapPost(CloudContract.DeviceLink, async (HttpContext http) =>
        {
            var request = (await http.Request.ReadFromJsonAsync<DeviceLinkRequest>(CloudContract.Json))!;
            if (IsOld) return Error(400, "Diese App kennt die Cloud nicht.", "app");
            (App, Platform) = (request.App, request.Platform);
            return Json(new DeviceLinkStart("KATZ-4711", new Uri(Address, "/Connect?code=KATZ-4711").ToString(), "poll", 600, 1));
        });
        app.MapPost(CloudContract.DeviceLinkPoll, async (HttpContext http) =>
        {
            var token = (await http.Request.ReadFromJsonAsync<DeviceLinkPollRequest>(CloudContract.Json))!.PollToken;
            if (token != "poll" && token != Left) return Json(new DeviceLinkPollResponse(DeviceLinkState.Expired));
            Left = null;
            return Json(IsAllowed switch
            {
                null => new DeviceLinkPollResponse(DeviceLinkState.Pending),
                false => new DeviceLinkPollResponse(DeviceLinkState.Denied),
                _ => new DeviceLinkPollResponse(DeviceLinkState.Approved, new DeviceLoginResponse(NewKey(), 7, WhoIs()))
            });
        });
        app.MapPost(CloudContract.DeviceLogout, (HttpContext http) =>
        {
            Forget(http);
            return Results.NoContent();
        });
    }

    private AccountInfo WhoIs() => new(Account, "Lena", "PC", "pixel", "1.0");

    protected override void Map(WebApplication app)
    {
        var api = Closed(app, "", () => Error(401, "Dieses Gerät ist nicht angemeldet."));
        api.MapGet(CloudContract.Account, () => Json(WhoIs()));
        MapSync(api);

        IResult Refused(Func<IResult> work) => HasDrive ? work() : Error(403, "Die Ablage ist abgeschaltet.");
        api.MapGet(DriveContract.Quota, () => Refused(() => Json(new DriveQuota(1, null, 0, 0, 1L << 40, DriveContract.MaxSimpleUploadBytes, DriveContract.ChunkBytes))));
        api.MapGet(DriveContract.Items, (long? parentId, int? offset, int? limit) => Refused(() =>
        {
            var folder = parentId is { } id ? Find(id) : null;
            if (parentId is not null && folder is not { IsFolder: true }) return Error(404, "Das gibt es nicht.");
            List<Node> all;
            lock (Nodes) all = [.. Nodes.Where(node => node.Parent == parentId && !node.IsTrashed).OrderByDescending(node => node.IsFolder).ThenByDescending(node => node.Modified)];
            // As MatCloud does it: the folder itself is the last step of the way.
            IReadOnlyList<DriveCrumb> way = folder is null ? [] : [.. Above(folder).Reverse().Append(folder).Select(step => new DriveCrumb(step.Id, step.Name))];
            return Json(new DriveListing(folder is null ? null : ItemOf(folder), way, [.. all.Skip(offset ?? 0).Take(limit ?? 200).Select(node => ItemOf(node))], all.Count, offset ?? 0, limit ?? 200));
        }));
        api.MapGet(DriveContract.Search, (string q, int? offset, int? limit) =>
        {
            var found = Nodes.Where(node => !node.IsTrashed && node.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            return Json(new DriveItemPage([.. found.Skip(offset ?? 0).Take(limit ?? 100).Select(node => ItemOf(node))], found.Count, offset ?? 0, limit ?? 100));
        });
        api.MapGet(DriveContract.Items + "/{id}", (long id) => Find(id) is { } node ? Json(ItemOf(node, isWhole: true)) : Error(404, "Das gibt es nicht."));
        api.MapGet(DriveContract.Items + "/{id}/content", (long id, HttpContext http) =>
        {
            if (Find(id) is not { IsFolder: false } node) return Error(404, "Das gibt es nicht.");
            http.Response.Headers.ETag = TagOf(node);
            return Results.Bytes(node.Content, "application/octet-stream");
        });
        api.MapPut(DriveContract.Items + "/{id}/content", async (long id, HttpContext http) =>
        {
            if (Find(id) is not { } node) return Error(404, "Das gibt es nicht.");
            var content = await BytesAsync(http);
            return Save(node, content, http.Request.Headers.IfMatch.ToString());
        });
        api.MapPost(DriveContract.Files, async (long? parentId, string name, string onConflict, HttpContext http) =>
        {
            Assert(onConflict == nameof(DriveNameConflict.Rename));
            if (IsFull) return Error(507, "Der Speicher ist voll.");
            return Json(ItemOf(Put(parentId, name, await BytesAsync(http)), isWhole: true), 201);
        });
        api.MapPost(DriveContract.Uploads, async (HttpContext http) =>
        {
            var request = (await http.Request.ReadFromJsonAsync<DriveUploadRequest>(CloudContract.Json))!;
            var id = Guid.NewGuid();
            _uploads[id] = new Upload(request);
            return Json(new DriveUploadState(id, request.Size, 0, DriveContract.ChunkBytes, DateTimeOffset.UtcNow.AddHours(1)), 201);
        });
        api.MapPut(DriveContract.Uploads + "/{id}/chunk", async (Guid id, long offset, HttpContext http) =>
        {
            var upload = _uploads[id];
            Assert(offset == upload.Content.Length);
            await http.Request.Body.CopyToAsync(upload.Content);
            return Json(new DriveUploadState(id, upload.Request.Size, upload.Content.Length, DriveContract.ChunkBytes, DateTimeOffset.UtcNow.AddHours(1)));
        });
        api.MapPost(DriveContract.Uploads + "/{id}/finish", (Guid id) =>
        {
            var (request, content) = (_uploads[id].Request, _uploads[id].Content.ToArray());
            return request.ItemId is { } node ? Save(Find(node)!, content, request.IfMatch ?? "") : Json(ItemOf(Put(request.ParentId, request.Name!, content), isWhole: true), 201);
        });
    }

    private Node Put(long? parent, string name, byte[] content)
    {
        var free = name;
        for (var number = 2; Nodes.Any(node => node.Parent == parent && node.Name == free); number++) free = $"{Path.GetFileNameWithoutExtension(name)} ({number.ToString(CultureInfo.InvariantCulture)}){Path.GetExtension(name)}";
        var made = File(free, parent is { } id ? Find(id) : null, content);
        made.Modified = DateTimeOffset.UtcNow;
        return made;
    }

    private IResult Save(Node node, byte[] content, string match)
    {
        if (match.Length == 0) return Error(428, "If-Match fehlt.");
        if (match != "*" && match != TagOf(node)) return Json(new DriveConflict("Die Datei wurde inzwischen geändert.", null, ItemOf(node)), 412);
        if (IsFull) return Error(507, "Der Speicher ist voll.");
        (node.Content, node.Version, node.Modified) = (content, node.Version + 1, DateTimeOffset.UtcNow);
        return Json(ItemOf(node, isWhole: true));
    }

    private void MapSync(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder api)
    {
        api.MapPost(SyncContract.Push, async (HttpContext http) =>
        {
            var request = (await http.Request.ReadFromJsonAsync<SyncPushRequest>(CloudContract.Json))!;
            var results = new List<SyncPushResult>();
            lock (_items)
            {
                foreach (var item in request.Items)
                {
                    Assert(SyncContract.IsValidCollection(item.Collection) && SyncContract.IsValidKey(item.Key));
                    if (_items.TryGetValue((item.Collection, item.Key), out var there) && there.UpdatedAt >= item.UpdatedAt) results.Add(new SyncPushResult(item.Collection, item.Key, there.Revision, false, there));
                    else
                    {
                        _items[(item.Collection, item.Key)] = item with { Revision = ++_revision };
                        results.Add(new SyncPushResult(item.Collection, item.Key, _revision, true));
                    }
                }
            }
            return Json(new SyncPushResponse(results, _revision));
        });
        api.MapGet(SyncContract.Changes, (long since, int limit) =>
        {
            lock (_items)
            {
                var items = _items.Values.Where(item => item.Revision > since).OrderBy(item => item.Revision).ToList();
                return Json(new SyncChangeSet([.. items.Take(limit)], _revision, items.Count > limit));
            }
        });
        api.MapGet(SyncContract.Wait, async (long since, int timeout, HttpContext http) =>
        {
            for (var end = DateTime.UtcNow.AddSeconds(timeout); _revision <= since && DateTime.UtcNow < end;) await Task.Delay(50, http.RequestAborted);
            return Json(new WaitResult(_revision));
        });
    }

    private static void Assert(bool isRight)
    {
        if (!isRight) throw new InvalidOperationException("Not as the contract says.");
    }
}
