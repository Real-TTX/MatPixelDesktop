using System.Text.Json;
using MatCloud.Contract;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Core.Places;

/// <summary>
/// Keeps the settings of the editor and the list of the connections the same on every computer of an account of MatCloud, through its general sync (<see cref="SyncContract"/>). The last writer wins.
/// A connection travels without its key: on another computer it waits for the sign-in. MatCloud itself is not in the list, it is the way.
/// </summary>
public sealed class CloudSync : IAsyncDisposable
{
    internal const string EditorCollection = "editor", SettingsKey = "settings", ConnectionCollection = "connections";
    private const int WaitSeconds = 25, Batch = 100;
    private static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(2), LongestPause = TimeSpan.FromSeconds(60), Gathering = TimeSpan.FromMilliseconds(500);

    /// <summary>What MatCloud has, as this computer knows it.</summary>
    private sealed record State
    {
        public string Cloud { get; init; } = "";
        public string Account { get; init; } = "";
        public long Revision { get; init; }
        /// <summary>Of the settings that are there.</summary>
        public DateTimeOffset Settings { get; init; }
        public IReadOnlyDictionary<string, Known> Connections { get; init; } = new Dictionary<string, Known>();
    }

    private sealed record Known(DateTimeOffset Changed, bool IsGone);
    private sealed record Shared(string? Kind, string? Address, string? Name);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Connections _connections;
    private readonly EditorSettings _settings;
    private readonly JsonFile<State> _file;
    private readonly TimeProvider _time;
    private readonly ILogger _log;
    private readonly CancellationTokenSource _ending = new();
    private readonly Lock _gate = new();
    private CancellationTokenSource _wake = new();
    private Task _loop = Task.CompletedTask;

    internal CloudSync(string file, Connections connections, EditorSettings settings, TimeProvider time, ILogger log)
    {
        (_file, _connections, _settings, _time, _log) = (new JsonFile<State>(file), connections, settings, time, log);
        _settings.Saved += Wake;
        _connections.Changed += Wake;
    }

    internal void Start() => _loop = Task.Run(RunAsync);

    /// <summary>Something has changed here: now, not when the waiting is over.</summary>
    private void Wake()
    {
        lock (_gate) _wake.Cancel();
    }

    private PlaceStatus? Cloud => _connections.All.FirstOrDefault(status => status.Connection.Kind == ConnectionKind.Cloud);

    private async Task RunAsync()
    {
        var pause = FirstPause;
        while (!_ending.IsCancellationRequested)
        {
            CancellationToken woken;
            lock (_gate)
            {
                if (_wake.IsCancellationRequested) _wake = new CancellationTokenSource();
                woken = _wake.Token;
            }
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(_ending.Token, woken);
            var rest = Timeout.InfiniteTimeSpan;
            try
            {
                if (Cloud is { State: not PlaceState.SignIn } cloud)
                {
                    await RoundAsync(_ending.Token);
                    pause = FirstPause;
                    await _connections.AskAsync(cloud.Connection.Id, place => ((CloudPlace)place).AskAsync(client => client.WaitAsync(_file.Read().Revision, WaitSeconds, waiting.Token), waiting.Token));
                    continue;
                }
            }
            // Something has changed here, or it is the end.
            catch (OperationCanceledException) { rest = Gathering; }
            catch (HostProblem problem) { (rest, pause) = (pause, pause * 2 < LongestPause ? pause * 2 : LongestPause); _log.LogInformation("MatCloud was not asked for changes: {Reason}", problem.Code); }
            catch (Exception exception) { rest = LongestPause; _log.LogWarning(exception, "The settings could not be kept in step"); }
            // Gathering what changes in the same moment is not cut short by it.
            try { await Task.Delay(rest, rest == Gathering ? _ending.Token : waiting.Token); }
            catch (OperationCanceledException) { }
        }
    }

    /// <summary>What has changed here goes up, then what has changed elsewhere comes down.</summary>
    /// <exception cref="HostProblem"></exception>
    internal async Task RoundAsync(CancellationToken cancellation)
    {
        if (Cloud is not { } cloud) return;
        var (id, account) = (cloud.Connection.Id, cloud.Connection.Account);
        // Another account knows nothing of this computer.
        _file.Update(state => state.Cloud == id && state.Account == account ? state : new State { Cloud = id, Account = account });
        var items = News();
        if (items.Count > 0)
        {
            var answer = await AskAsync(id, client => client.PushAsync(new SyncPushRequest(items), cancellation), cancellation);
            foreach (var (item, result) in items.Join(answer.Results, item => (item.Collection, item.Key), result => (result.Collection, result.Key), (item, result) => (item, result)))
                await TakeAsync(result is { Applied: false, Current: { } current } ? current : item);
        }
        while (true)
        {
            var revision = _file.Read().Revision;
            var changes = await AskAsync(id, client => client.GetChangesAsync(revision, Batch, cancellation), cancellation);
            foreach (var item in changes.Items) await TakeAsync(item);
            _file.Update(state => state with { Revision = changes.Items.Count > 0 ? changes.Items[^1].Revision : Math.Max(revision, changes.Latest) });
            if (!changes.HasMore || changes.Items.Count == 0) return;
        }
    }

    private Task<T> AskAsync<T>(string id, Func<MatCloudClient, Task<T>> work, CancellationToken cancellation) => _connections.AskAsync(id, place => ((CloudPlace)place).AskAsync(work, cancellation));

    /// <summary>What MatCloud does not have yet.</summary>
    private List<SyncItemDto> News()
    {
        var state = _file.Read();
        var items = new List<SyncItemDto>();
        if (_settings.Read() is { Value: { } value } kept && kept.Changed > state.Settings) items.Add(new SyncItemDto { Collection = EditorCollection, Key = SettingsKey, Data = value.GetRawText(), UpdatedAt = kept.Changed });
        var here = _connections.All.Where(IsShared).ToDictionary(status => status.Connection.Id);
        foreach (var (key, status) in here)
            if (!state.Connections.TryGetValue(key, out var known) || Whole(status.Connection.Changed) > known.Changed)
                items.Add(new SyncItemDto { Collection = ConnectionCollection, Key = key, UpdatedAt = Whole(status.Connection.Changed), Data = JsonSerializer.Serialize(new Shared(status.Connection.Kind, status.Connection.Address, status.Name), Json) });
        foreach (var (key, known) in state.Connections)
            if (!known.IsGone && !here.ContainsKey(key))
                items.Add(new SyncItemDto { Collection = ConnectionCollection, Key = key, UpdatedAt = Whole(_time.GetUtcNow()) is var now && now > known.Changed ? now : known.Changed.AddMilliseconds(1), IsDeleted = true });
        return items;
    }

    private static bool IsShared(PlaceStatus status) => status.Connection.Kind is ConnectionKind.Server or ConnectionKind.Photo;

    /// <summary>What MatCloud has now. The same thing twice changes nothing.</summary>
    private async Task TakeAsync(SyncItemDto item)
    {
        if (item is { Collection: EditorCollection, Key: SettingsKey })
        {
            if (item is { IsDeleted: false, Data: { Length: <= EditorSettings.Limit } text } && ValueOf(text) is { } value) _settings.Take(value, item.UpdatedAt);
            _file.Update(state => state with { Settings = Later(state.Settings, item.UpdatedAt) });
        }
        else if (item.Collection == ConnectionCollection)
        {
            var before = _file.Read().Connections.GetValueOrDefault(item.Key);
            var isHere = _connections.Find(item.Key) is not null;
            // Older than what has been here; or disconnected on this computer just now, which MatCloud hears next.
            if (before is not null && (item.UpdatedAt < before.Changed || item.UpdatedAt == before.Changed && before.IsGone == item.IsDeleted)) return;
            if (item.IsDeleted) await _connections.LeaveAsync(item.Key);
            else if (!isHere && Read(item) is var (kind, address)) _connections.Add(kind, address, item.UpdatedAt);
            _file.Update(state => state with { Connections = new Dictionary<string, Known>(state.Connections) { [item.Key] = new Known(item.UpdatedAt, item.IsDeleted) } });
        }
    }

    private static JsonElement? ValueOf(string text)
    {
        try { return JsonSerializer.Deserialize<JsonElement>(text) is { ValueKind: JsonValueKind.Object } value ? value : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>Only what a person could have typed here themselves.</summary>
    private static (string Kind, string Address)? Read(SyncItemDto item)
    {
        try
        {
            if (JsonSerializer.Deserialize<Shared>(item.Data ?? "null", Json) is not { Kind: ConnectionKind.Server or ConnectionKind.Photo, Address: { } typed } shared) return null;
            var address = PlaceAddress.TextOf(PlaceAddress.Parse(typed));
            return PlaceAddress.IdOf(shared.Kind, address) == item.Key ? (shared.Kind, address) : null;
        }
        catch (Exception exception) when (exception is JsonException or ConnectException) { return null; }
    }

    private static DateTimeOffset Later(DateTimeOffset one, DateTimeOffset other) => one > other ? one : other;
    private static DateTimeOffset Whole(DateTimeOffset moment) => DateTimeOffset.FromUnixTimeMilliseconds(moment.ToUnixTimeMilliseconds());

    public async ValueTask DisposeAsync()
    {
        _settings.Saved -= Wake;
        _connections.Changed -= Wake;
        await _ending.CancelAsync();
        await _loop;
        _ending.Dispose();
    }
}
