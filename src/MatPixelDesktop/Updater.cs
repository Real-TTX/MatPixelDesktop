using Avalonia.Threading;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Core.Platform;
using Microsoft.Extensions.Logging;

namespace MatPixelDesktop;

/// <summary>Looks for a new version a few times a day and loads it. It is put in place when MatPixel ends, never while somebody works.</summary>
internal sealed class Updater : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(20) };
    private readonly MatPixelApp _core;
    private readonly Updates _updates;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(2) };
    private DateTimeOffset _next;
    private string? _package;
    private bool _isBusy, _isStarted;

    /// <param name="updates">Another place to look for new versions (tests).</param>
    public Updater(MatPixelApp core, Updates? updates = null)
    {
        _core = core;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("MatPixel");
        _updates = updates ?? new Updates(core.Paths, _http, App.Channel, App.Build, core.LogFor<Updater>());
        _timer.Tick += (_, _) => _ = LookAsync();
        if (!CanUpdate) return;
        _timer.Start();
        _ = LookAsync();
    }

    /// <summary>A build of a developer has nothing to look for, and what MatLauncher has installed it also keeps up to date.</summary>
    public static bool CanUpdate => App.Channel == Updates.Channel && App.IsInstalled && !LauncherLink.IsManaged;

    /// <summary>The newer version that was found.</summary>
    public UpdateManifest? Found { get; private set; }

    public event Action? Changed;

    /// <returns>True when there is a newer one.</returns>
    public async Task<bool> CheckAsync()
    {
        _next = DateTimeOffset.UtcNow.AddHours(6);
        Found = await _updates.FindAsync(default);
        Changed?.Invoke();
        return Found is not null;
    }

    /// <summary>Loads it, unless that has been done.</summary>
    public async Task<bool> LoadAsync() => _package is not null || (_package = await Task.Run(() => _updates.LoadAsync(default))) is not null;

    /// <summary>Puts it in place; MatPixel has to end right after that.</summary>
    public void Install()
    {
        if (_package is null || _isStarted) return;
        _isStarted = true;
        _updates.Start(_package, startsAgain: true);
    }

    /// <summary>
    /// Windows logs off or shuts down. It would end the setup of an update halfway, and that build would then count as one that failed: the update waits until somebody closes MatPixel.
    /// </summary>
    public bool IsSessionEnding { get; set; }

    public void InstallAtEnd()
    {
        if (_package is null || _isStarted || IsSessionEnding || !_core.Settings.Read().UpdatesItself) return;
        _isStarted = true;
        try { _updates.Start(_package, startsAgain: false); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception) { _core.LogFor<Updater>().LogWarning("The update could not start: {Reason}", exception.Message); }
    }

    internal async Task LookAsync()
    {
        if (_isBusy || !_core.Settings.Read().UpdatesItself || _package is not null || DateTimeOffset.UtcNow < _next) return;
        _isBusy = true;
        try
        {
            if (_next == default) await Task.Run(_updates.CleanUp);
            if (await CheckAsync() && _updates.MayInstallItself(Found!)) await LoadAsync();
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            _core.LogFor<Updater>().LogInformation("No update: {Reason}", exception.Message);
            _next = DateTimeOffset.UtcNow.AddHours(1);
        }
        finally { _isBusy = false; }
    }

    public void Dispose()
    {
        _timer.Stop();
        _http.Dispose();
    }
}
