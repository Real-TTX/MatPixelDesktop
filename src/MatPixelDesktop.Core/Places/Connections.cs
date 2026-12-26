using System.Net;
using System.Text.Json;
using MatCloud.Contract;
using MatDesktop;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Core.Places;

/// <summary>How a connection stands, as its last request showed; the words are those of docs/HOST.md of MatPixel.</summary>
public static class PlaceState
{
    public const string Ok = "ok", Away = "away", SignIn = "signin";
}

/// <param name="Name">"pixel.example.com", "MatCloud".</param>
/// <param name="State">One of <see cref="PlaceState"/>.</param>
public sealed record PlaceStatus(Connection Connection, string Name, string State, PlaceAbility Ability);

/// <summary>The code the person compares in the browser, and the page it belongs to.</summary>
public sealed record SignInCode(string Code, string Page);

/// <summary>
/// The connections of this MatPixel and the places behind them. Any number of servers and of MatPhotos, one MatCloud. The keys lie where the system keeps such things
/// (<see cref="MatTokenStore"/>), and every request goes through <see cref="AskAsync{T}"/>, which notices how the connection stands.
/// </summary>
public sealed class Connections : IAsyncDisposable
{
    /// <summary>Under this name a MatPixel server knows the program.</summary>
    public const string ClientId = "matpixel-desktop";
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(60), GoodBye = TimeSpan.FromSeconds(10);

    private sealed class Live(IPlace place, string state)
    {
        public IPlace Place { get; } = place;
        public string State { get; set; } = state;
        public DateTimeOffset Checked { get; set; }
    }

    private readonly JsonFile<ConnectionList> _file;
    private readonly MatTokenStore _tokens;
    private readonly TimeProvider _time;
    private readonly ILogger _log;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Live> _live = [];
    private readonly CancellationTokenSource _ending = new();
    private Task _watch = Task.CompletedTask;

    internal Connections(string file, MatTokenStore tokens, TimeProvider time, ILogger log) => (_file, _tokens, _time, _log) = (new JsonFile<ConnectionList>(file), tokens, time, log);

    /// <summary>Another connection, or one stands differently now. Any thread.</summary>
    public event Action? Changed;
    /// <summary>The id of a connection that is gone. Any thread.</summary>
    public event Action<string>? Removed;

    /// <summary>What there is, answered at once from what is known.</summary>
    public IReadOnlyList<PlaceStatus> All
    {
        get { lock (_gate) return [.. _file.Read().Connections.Select(connection => StatusOf(connection, LiveOf(connection)))]; }
    }

    public PlaceStatus? Find(string id)
    {
        lock (_gate) return _file.Read().Connections.FirstOrDefault(connection => connection.Id == id) is { } connection ? StatusOf(connection, LiveOf(connection)) : null;
    }

    private static PlaceStatus StatusOf(Connection connection, Live live) => new(connection, PlaceAddress.NameOf(connection.Kind, connection.Address), live.State, live.Place.Ability);

    private Live LiveOf(Connection connection)
    {
        if (_live.TryGetValue(connection.Id, out var live)) return live;
        return _live[connection.Id] = new Live(Make(connection, () => _tokens.Read(connection.Id, connection.Key)), connection.NeedsSignIn ? PlaceState.SignIn : PlaceState.Ok);
    }

    private static IPlace Make(Connection connection, Func<string?> key)
    {
        var (address, name) = (new Uri(connection.Address), PlaceAddress.NameOf(connection.Kind, connection.Address));
        return connection.Kind switch
        {
            ConnectionKind.Server => new ServerPlace(address, name, key, connection.Can),
            ConnectionKind.Cloud => new CloudPlace(address, name, key, connection.Can),
            ConnectionKind.Photo => new PhotoPlace(address, name, key, connection.Can),
            _ => throw new NotSupportedException(connection.Kind)
        };
    }

    // ---------------------------------------------------------------------------------------- requests

    /// <summary>The one way to a place.</summary>
    /// <exception cref="HostProblem">Also when the connection is gone.</exception>
    public async Task<T> AskAsync<T>(string id, Func<IPlace, Task<T>> work)
    {
        var place = Reach(id);
        try
        {
            var result = await work(place);
            Stands(id, place, PlaceState.Ok);
            return result;
        }
        catch (HostProblem problem)
        {
            if (problem.Code == HostProblem.SignIn) Stands(id, place, PlaceState.SignIn);
            // Too many requests: it is there.
            else if (problem.Code == HostProblem.Away && problem.InnerException is not PlaceAnswerException { Status: 429 }) Stands(id, place, PlaceState.Away);
            if (problem.Place is not null) throw;
            throw new HostProblem(problem.Code, problem.InnerException ?? problem, problem.File, NameOf(id));
        }
    }

    public Task AskAsync(string id, Func<IPlace, Task> work) => AskAsync(id, async place =>
    {
        await work(place);
        return true;
    });

    private IPlace Reach(string id)
    {
        lock (_gate) return _file.Read().Connections.FirstOrDefault(connection => connection.Id == id) is { } connection ? LiveOf(connection).Place : throw new HostProblem(HostProblem.Gone);
    }

    private string? NameOf(string id) => Find(id)?.Name;

    private void Stands(string id, IPlace place, string state)
    {
        lock (_gate)
        {
            // Another key has taken its place in the meantime.
            if (!_live.TryGetValue(id, out var live) || live.Place != place) return;
            live.Checked = _time.GetUtcNow();
            if (live.State == state) return;
            live.State = state;
            Keep(id, connection => connection with { NeedsSignIn = state == PlaceState.SignIn });
        }
        Changed?.Invoke();
    }

    private void Keep(string id, Func<Connection, Connection> change)
    {
        if (_file.Read().Connections.FirstOrDefault(connection => connection.Id == id) is not { } before || change(before) == before) return;
        _file.Update(list => list with { Connections = [.. list.Connections.Select(connection => connection.Id == id ? change(connection) : connection)] });
    }

    // ---------------------------------------------------------------------------------------- how they stand

    /// <summary>Looks at all of them now, and from then on every half minute at those that are away.</summary>
    internal void Start()
    {
        LookAgain();
        _watch = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
            try
            {
                while (await timer.WaitForNextTickAsync(_ending.Token))
                    foreach (var status in All.Where(status => status.State == PlaceState.Away)) await TryCheckAsync(status.Connection.Id);
            }
            catch (OperationCanceledException) { }
        });
    }

    /// <summary>Asks those nobody has asked for a minute; what comes of it is told by <see cref="Changed"/>.</summary>
    public void LookAgain()
    {
        List<string> old;
        lock (_gate) old = [.. All.Where(status => status.State != PlaceState.SignIn && _live[status.Connection.Id].Checked < _time.GetUtcNow() - Fresh).Select(status => status.Connection.Id)];
        foreach (var id in old)
        {
            lock (_gate) if (_live.TryGetValue(id, out var live)) live.Checked = _time.GetUtcNow();
            _ = Task.Run(() => TryCheckAsync(id));
        }
    }

    private async Task TryCheckAsync(string id)
    {
        try { await CheckAsync(id, _ending.Token); }
        catch (Exception exception) when (exception is HostProblem or OperationCanceledException or ObjectDisposedException) { }
        catch (Exception exception) { _log.LogWarning(exception, "A connection could not be checked"); }
    }

    /// <summary>Asks the server whether it is there and knows this computer.</summary>
    /// <exception cref="HostProblem">When not.</exception>
    public async Task CheckAsync(string id, CancellationToken cancellation = default)
    {
        lock (_gate)
        {
            // A keychain that was locked may be open now.
            if (_live.TryGetValue(id, out var live) && live.State == PlaceState.SignIn) Forget(id);
        }
        var info = await AskAsync(id, place => place.CheckAsync(cancellation));
        bool isNew;
        lock (_gate)
        {
            var before = _file.Read().Connections.FirstOrDefault(connection => connection.Id == id);
            isNew = before is not null && (before.Account != info.Account && info.Account.Length > 0 || !before.Can.SequenceEqual(info.Can));
            if (isNew) Keep(id, connection => connection with { Account = info.Account.Length > 0 ? info.Account : connection.Account, Can = info.Can });
        }
        if (isNew) Changed?.Invoke();
    }

    private void Forget(string id)
    {
        if (_live.Remove(id, out var live)) live.Place.Dispose();
    }

    // ---------------------------------------------------------------------------------------- from other computers

    /// <summary>A server that is connected on another computer of the person: it is in the list and waits for the sign-in.</summary>
    internal void Add(string kind, string address, DateTimeOffset changed)
    {
        var id = PlaceAddress.IdOf(kind, address);
        var isNew = false;
        lock (_gate)
            _file.Update(list => (isNew = list.Connections.All(connection => connection.Id != id)) ? list with { Connections = [.. list.Connections, new Connection(id, kind, address) { NeedsSignIn = true, Changed = changed }] } : list);
        if (isNew) Changed?.Invoke();
    }

    /// <summary>It has been disconnected on another computer. One that works here stays: it has a key of its own.</summary>
    internal async Task LeaveAsync(string id)
    {
        if (Find(id) is { State: PlaceState.SignIn }) await DisconnectAsync(id);
    }

    // ---------------------------------------------------------------------------------------- connecting

    /// <summary>
    /// Connects a server: the person allows this computer in the browser. The same server again gets a new key and keeps its files. Call it on the thread of the window; <paramref name="show"/> and
    /// <paramref name="open"/> are called there.
    /// </summary>
    /// <param name="show">Gets the code to compare.</param>
    /// <param name="open">Opens the page of the server.</param>
    /// <exception cref="ConnectException">With a sentence for the person.</exception>
    public async Task<Connection> ConnectAsync(string kind, string? typed, Action<SignInCode> show, Action<string> open, CancellationToken cancellation)
    {
        var address = PlaceAddress.TextOf(PlaceAddress.Parse(typed));
        var id = PlaceAddress.IdOf(kind, address);
        if (kind == ConnectionKind.Cloud && All.Any(status => status.Connection.Kind == ConnectionKind.Cloud && status.Connection.Id != id)) throw new ConnectException(T("MatCloud ist schon verbunden. Trenne es zuerst.", "MatCloud is connected already. Disconnect it first."));
        var (key, account) = kind == ConnectionKind.Cloud ? await SignInAtCloudAsync(address, show, open, cancellation) : await SignInAsync(address, show, open, cancellation);
        return await KeepAsync(id, kind, address, key, account, cancellation);
    }

    private async Task<Connection> KeepAsync(string id, string kind, string address, string key, string account, CancellationToken cancellation)
    {
        var connection = new Connection(id, kind, address) { Account = account, Changed = _time.GetUtcNow() };
        using (var place = Make(connection, () => key))
        {
            try
            {
                var info = await place.CheckAsync(cancellation);
                connection = connection with { Account = info.Account.Length > 0 ? info.Account : account, Can = info.Can };
                // Not on the thread of the window: a Mac starts a program for it.
                connection = connection with { Key = await Task.Run(() => _tokens.Save(id, key), CancellationToken.None) };
            }
            catch (Exception exception) when (exception is HostProblem or InvalidOperationException or OperationCanceledException)
            {
                // Nobody would ever use this key.
                await SignOutAsync(place);
                if (exception is OperationCanceledException) throw;
                throw new ConnectException(exception is not HostProblem ? T("Der Schlüsselbund ist gesperrt.", "The keychain is locked.") : exception is HostProblem { Code: HostProblem.Away } away ? away.Text : NoSuchServer(kind), exception);
            }
        }
        IPlace? before = null;
        lock (_gate)
        {
            if (_live.Remove(id, out var live)) before = live.Place;
            _file.Update(list => list with { Connections = [.. list.Connections.Any(item => item.Id == id) ? list.Connections.Select(item => item.Id == id ? connection : item) : [.. list.Connections, connection]] });
        }
        before?.Dispose();
        Changed?.Invoke();
        return connection;
    }

    private static async Task<(string Key, string Account)> SignInAsync(string address, Action<SignInCode> show, Action<string> open, CancellationToken cancellation)
    {
        using var client = new MatDeviceClient(new MatDeviceClientOptions(address, ClientId, MatDeviceClient.DefaultDeviceName("MatPixel")) { UserAgent = PlaceHttp.UserAgent });
        var code = new Told(show);
        var result = await client.SignInAsync(open, code, cancellation);
        return result.Outcome switch
        {
            MatDeviceOutcome.SignedIn => (result.Token!, result.AccountName ?? ""),
            MatDeviceOutcome.Cancelled => throw new OperationCanceledException(cancellation),
            MatDeviceOutcome.Denied => throw new ConnectException(T("Der Computer wurde im Browser abgelehnt.", "The computer was refused in the browser.")),
            MatDeviceOutcome.Expired => throw new ConnectException(T("Der Code ist abgelaufen. Verbinde noch einmal.", "The code has expired. Connect once more.")),
            MatDeviceOutcome.Unreachable => throw new ConnectException(T($"{new Uri(address).Authority} ist gerade nicht erreichbar.", $"{new Uri(address).Authority} cannot be reached right now.")),
            MatDeviceOutcome.NotSupported => throw new ConnectException(T("Unter dieser Adresse kann sich kein Programm anmelden.", "No program can sign in at this address.")),
            _ => throw new ConnectException(T("Die Anmeldung hat nicht geklappt.", "The sign-in did not work."), new InvalidOperationException(result.Detail))
        };
    }

    /// <summary>MatCloud has a sign-in of its own (docs/CONTRACT.md there).</summary>
    private static async Task<(string Key, string Account)> SignInAtCloudAsync(string address, Action<SignInCode> show, Action<string> open, CancellationToken cancellation)
    {
        using var client = CloudPlace.ClientOf(address, null);
        try
        {
            var start = await client.StartLinkAsync(new DeviceLinkRequest(CloudName.OfDevice, CloudName.OfPlatform, CloudName.OfVersion, CloudApps.Pixel), cancellation);
            if (!Uri.TryCreate(start.VerificationUrl, UriKind.Absolute, out var page) || page.Scheme != Uri.UriSchemeHttps && page.Scheme != Uri.UriSchemeHttp) throw new ConnectException(NoSuchServer(ConnectionKind.Cloud));
            show(new SignInCode(start.Code, start.VerificationUrl));
            open(start.VerificationUrl);
            var login = await client.WaitForLinkAsync(start, cancellation);
            return (login.Token, login.Account.UserName);
        }
        catch (CloudException exception)
        {
            throw new ConnectException(exception switch
            {
                { IsForbidden: true } => T("Der Computer wurde im Browser abgelehnt.", "The computer was refused in the browser."),
                { StatusCode: HttpStatusCode.RequestTimeout } => T("Der Code ist abgelaufen. Verbinde noch einmal.", "The code has expired. Connect once more."),
                { Field: "app" } => T("Dieses MatCloud ist zu alt für MatPixel.", "This MatCloud is too old for MatPixel."),
                _ => NoSuchServer(ConnectionKind.Cloud)
            }, exception);
        }
        catch (Exception exception) when (exception is JsonException) { throw new ConnectException(NoSuchServer(ConnectionKind.Cloud), exception); }
        catch (Exception exception) when (exception is HttpRequestException or IOException || exception is OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            throw new ConnectException(T($"{new Uri(address).Authority} ist gerade nicht erreichbar.", $"{new Uri(address).Authority} cannot be reached right now."), exception);
        }
    }

    /// <summary>
    /// Fetches the sign-in MatLauncher has left when it installed MatPixel (<see cref="CloudHandoff"/>): MatCloud is connected without the browser. It is good for one time and one day, and stays
    /// while MatCloud does not answer.
    /// </summary>
    public async Task TakeHandoverAsync()
    {
        if (!CloudHandoff.Exists(CloudApps.Pixel)) return;
        if (All.Any(status => status.Connection.Kind == ConnectionKind.Cloud) || CloudHandoff.Find(CloudApps.Pixel) is not { } left)
        {
            CloudHandoff.Remove(CloudApps.Pixel);
            return;
        }
        try
        {
            var address = PlaceAddress.TextOf(PlaceAddress.Parse(left.ServerUrl));
            using var client = CloudPlace.ClientOf(address, null);
            var login = await client.RedeemHandoffAsync(left, _ending.Token);
            CloudHandoff.Remove(CloudApps.Pixel);
            if (login is null) return;
            await KeepAsync(PlaceAddress.IdOf(ConnectionKind.Cloud, address), ConnectionKind.Cloud, address, login.Token, login.Account.UserName, _ending.Token);
            _log.LogInformation("MatCloud is connected with the sign-in of MatLauncher");
        }
        catch (Exception exception) when (exception is CloudException or HttpRequestException or IOException or JsonException or ConnectException or OperationCanceledException)
        {
            _log.LogWarning("The sign-in of MatLauncher could not be used: {Reason}", exception.Message);
        }
    }

    /// <summary>At once and on the same thread; <see cref="Progress{T}"/> would come after the browser.</summary>
    private sealed class Told(Action<SignInCode> show) : IProgress<MatDeviceStart>
    {
        public void Report(MatDeviceStart value) => show(new SignInCode(value.UserCode, value.VerificationUrl));
    }

    private static string NoSuchServer(string kind) => kind switch
    {
        ConnectionKind.Photo => T("Unter dieser Adresse antwortet kein MatPhoto.", "No MatPhoto answers at this address."),
        ConnectionKind.Cloud => T("Unter dieser Adresse antwortet kein MatCloud.", "No MatCloud answers at this address."),
        _ => T("Unter dieser Adresse antwortet kein MatPixel.", "No MatPixel answers at this address.")
    };

    /// <summary>Ends a connection. The pictures stay where they are; the server forgets this computer when it can be reached.</summary>
    public async Task DisconnectAsync(string id)
    {
        IPlace place;
        lock (_gate)
        {
            if (_file.Read().Connections.FirstOrDefault(connection => connection.Id == id) is not { } connection) return;
            place = LiveOf(connection).Place;
            _live.Remove(id);
            _file.Update(list => list with { Connections = [.. list.Connections.Where(connection => connection.Id != id)] });
        }
        Changed?.Invoke();
        Removed?.Invoke(id);
        await SignOutAsync(place);
        place.Dispose();
        await Task.Run(() => _tokens.Delete(id));
    }

    private async Task SignOutAsync(IPlace place)
    {
        using var ending = new CancellationTokenSource(GoodBye);
        try { await place.SignOutAsync(ending.Token); }
        // Away, or it has forgotten this computer long ago.
        catch (Exception exception) when (exception is HostProblem or OperationCanceledException) { _log.LogInformation("The server could not be told about the end of the connection"); }
    }

    public async ValueTask DisposeAsync()
    {
        await _ending.CancelAsync();
        await _watch;
        lock (_gate)
        {
            foreach (var live in _live.Values) live.Place.Dispose();
            _live.Clear();
        }
        _ending.Dispose();
    }
}
