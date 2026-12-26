using MatDesktop;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Places;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Core.Business;

/// <summary>Everything one running MatPixel shares: its settings, the files it knows and the service behind the editor.</summary>
public sealed class MatPixelApp : IAsyncDisposable
{
    /// <summary>
    /// Where the editor answers. The browser keeps the open pictures for this address, so it has to be the same at every start; no other program of the family uses it. A second person at
    /// the same computer gets one of the next numbers at the first start and keeps it.
    /// </summary>
    public const int PreferredPort = 47101;
    private const int Neighbours = 20;

    private readonly ILoggerFactory _logs;
    private readonly JsonFile<EditorState> _session;
    private EditorService? _editor;

    /// <param name="tokens">Where the keys of the connections lie; tests have one of their own.</param>
    public MatPixelApp(AppPaths paths, string version, TimeProvider? time = null, WebContent? web = null, MatTokenStore? tokens = null)
    {
        time ??= TimeProvider.System;
        (Paths, Version) = (paths, version);
        _logs = LoggerFactory.Create(logging => logging.AddProvider(new FileLog(paths.LogFolder)));
        Settings = new JsonFile<AppSettings>(paths.SettingsFile);
        _session = new JsonFile<EditorState>(Path.Combine(paths.DataFolder, "session.json"));
        var previews = Path.Combine(paths.DataFolder, "previews");
        Connections = new Connections(Path.Combine(paths.DataFolder, "connections.json"), tokens ?? new MatTokenStore(paths.KeyName), time, LogFor<Connections>());
        Files = new FileStore(Path.Combine(paths.DataFolder, "files.json"), previews, time, Connections);
        Connections.Removed += Files.LeavePlace;
        EditorSettings = new EditorSettings(Path.Combine(paths.DataFolder, "editor.json"), time);
        Sync = new CloudSync(Path.Combine(paths.DataFolder, "sync.json"), Connections, EditorSettings, time, LogFor<CloudSync>());
        Previews = new Previews(previews);
        Web = web ?? WebContent.Find();
    }

    public AppPaths Paths { get; }
    public string Version { get; }
    public JsonFile<AppSettings> Settings { get; }
    public FileStore Files { get; }
    public Connections Connections { get; }
    public EditorSettings EditorSettings { get; }
    public CloudSync Sync { get; }
    public Previews Previews { get; }
    public WebContent Web { get; }
    public EditorService Editor => _editor ?? throw new InvalidOperationException("The editor has not been started.");

    /// <summary>False when the usual address was taken: pictures from the last time come back as soon as it is free again.</summary>
    public bool IsAtUsualAddress { get; private set; } = true;

    /// <summary>What was open when somebody last looked, also before a crash.</summary>
    public EditorState Session
    {
        get => _session.Read();
        set
        {
            var kept = value with { IsBusy = false };
            if (kept != _session.Read()) _session.Update(_ => kept);
        }
    }

    public ILogger<T> LogFor<T>() => _logs.CreateLogger<T>();

    /// <param name="patience">How long it waits for its usual address: another MatPixel may just be ending.</param>
    public async Task StartEditorAsync(IEditorHost host, TimeSpan? patience = null)
    {
        var settings = Settings.Read();
        var editor = new EditorService(Web, Files, Connections, EditorSettings, host, Version) { Theme = settings.Theme, Language = CoreLanguage.IsGerman ? "de" : "en" };
        editor.Failed += exception => LogFor<EditorService>().LogError(exception, "The editor asked for something that did not work");
        var log = LogFor<MatPixelApp>();
        if (Web.Folder is { } folder) log.LogInformation("The editor comes from {Folder}", folder);
        var isFirst = settings.Port == 0;
        var usual = isFirst ? PreferredPort : settings.Port;
        var isStarted = await editor.TryStartAsync(usual);
        for (var end = DateTime.UtcNow + (patience ?? TimeSpan.FromSeconds(isFirst ? 0 : 4)); !isStarted && DateTime.UtcNow < end; isStarted = await editor.TryStartAsync(usual)) await Task.Delay(250);
        for (var port = PreferredPort; !isStarted && port < PreferredPort + Neighbours; port++) isStarted = port != usual && await editor.TryStartAsync(port);
        if (!isStarted && !await editor.TryStartAsync(0)) throw new IOException("No address is free on this computer.");
        if (isFirst) Settings.Update(now => now with { Port = editor.Port });
        else if (editor.Port != usual)
        {
            IsAtUsualAddress = false;
            log.LogWarning("Port {Usual} is taken, the editor answers at {Port} this time: open pictures of the last time are not there", usual, editor.Port);
        }
        log.LogInformation("The editor answers at port {Port}", editor.Port);
        _editor = editor;
        Connections.Start();
        Sync.Start();
        _ = Task.Run(Previews.CleanUp);
    }

    // ---------------------------------------------------------------------------------------- folders

    public IReadOnlyList<PictureFolder> Folders => [.. Settings.Read().Folders.Select(folder => new PictureFolder(folder))];

    public event Action? FoldersChanged;

    /// <summary>Shows a folder on the start page. False when it is there already.</summary>
    public bool Connect(string folder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (Settings.Read().Folders.Contains(full, StringComparer.OrdinalIgnoreCase)) return false;
        Settings.Update(settings => settings with { Folders = [.. settings.Folders, full] });
        FoldersChanged?.Invoke();
        return true;
    }

    /// <summary>The folder and its pictures stay.</summary>
    public void Disconnect(string folder)
    {
        Settings.Update(settings => settings with { Folders = [.. settings.Folders.Where(item => item != folder)] });
        FoldersChanged?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        if (_editor is not null) await _editor.DisposeAsync();
        await Sync.DisposeAsync();
        await Connections.DisposeAsync();
        Web.Dispose();
        _logs.Dispose();
    }
}
