using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Core.Storage;

/// <summary>
/// Looks at the files of the open pictures every few seconds and tells when somebody else has written one. Asking works at every NAS; the notices of the system
/// (FileSystemWatcher) do not arrive from many of them.
/// </summary>
public sealed class FileWatch : IAsyncDisposable
{
    private sealed class Watched(string known)
    {
        /// <summary>The stamp of the page.</summary>
        public string Known { get; set; } = known;
        /// <summary>The last one the page was told of: nobody hears of the same change twice.</summary>
        public string Told { get; set; } = known;
        public bool IsAsked { get; set; }
        /// <summary>A server is asked less often than a disk.</summary>
        public long Next { get; set; }
    }

    private readonly Dictionary<string, Watched> _files = [];
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _ending = new();
    private readonly FileStore _store;
    private readonly Action<PictureFile> _changed;
    private readonly Task _loop;

    public FileWatch(FileStore store, Action<PictureFile> changed, TimeSpan every)
    {
        (_store, _changed) = (store, changed);
        store.Written += Know;
        _loop = RunAsync(every);
    }

    /// <summary>The files of the open pictures with the stamps the page has; exactly these are watched from now on.</summary>
    public void Watch(IEnumerable<(string Id, string Stamp)> files)
    {
        lock (_gate)
        {
            var wanted = files.Where(file => file.Stamp.Length > 0).DistinctBy(file => file.Id).ToDictionary(file => file.Id, file => file.Stamp);
            foreach (var id in _files.Keys.Where(id => !wanted.ContainsKey(id)).ToList()) _files.Remove(id);
            foreach (var (id, stamp) in wanted)
            {
                if (!_files.TryGetValue(id, out var file)) _files[id] = new Watched(stamp);
                // The page repeats itself; only another stamp says something new.
                else if (file.Known != stamp) (file.Known, file.Told) = (stamp, stamp);
            }
        }
    }

    /// <summary>How long nobody is told of a file after the page got <see cref="HostProblem.Changed"/> for it: it has just asked the person, and a second question would lie over the first.</summary>
    internal TimeSpan Quiet { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The page wanted to write the file and heard that somebody else has. Whoever leaves it at that is offered the new one later.</summary>
    public void Refused(string id)
    {
        lock (_gate)
            if (_files.TryGetValue(id, out var file)) file.Next = Environment.TickCount64 + (long)Quiet.TotalMilliseconds;
    }

    private void Know(PictureFile file)
    {
        lock (_gate)
            if (_files.TryGetValue(file.Id, out var watched)) watched.Told = file.Stamp;
    }

    private async Task RunAsync(TimeSpan every)
    {
        using var timer = new PeriodicTimer(every);
        try
        {
            while (await timer.WaitForNextTickAsync(_ending.Token))
            {
                List<string> ids;
                var now = Environment.TickCount64;
                lock (_gate) ids = [.. _files.Where(file => !file.Value.IsAsked && file.Value.Next <= now).Select(file => file.Key)];
                // A share that hangs holds up nobody but itself.
                foreach (var id in ids) _ = AskAsync(id);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task AskAsync(string id)
    {
        var pause = _store.WatchEvery(id);
        long next;
        lock (_gate)
        {
            if (!_files.TryGetValue(id, out var file)) return;
            next = file.Next = pause is { } wait ? Environment.TickCount64 + (long)wait.TotalMilliseconds : long.MaxValue;
            if (pause is null) return;
            file.IsAsked = true;
        }
        PictureFile? now = null;
        try { now = await _store.DescribeAsync(id, _ending.Token); }
        // Away or gone: the page hears of it when it saves. What could not be written on this computer is no reason to stop looking.
        catch (Exception exception) when (exception is HostProblem or OperationCanceledException or ObjectDisposedException or IOException or UnauthorizedAccessException) { }
        lock (_gate)
        {
            if (!_files.TryGetValue(id, out var file)) return;
            file.IsAsked = false;
            if (now is null || now.Stamp == file.Told || now.Stamp == file.Known || file.Next != next) return;
            file.Told = now.Stamp;
        }
        _changed(now);
    }

    public async ValueTask DisposeAsync()
    {
        _store.Written -= Know;
        await _ending.CancelAsync();
        await _loop;
        _ending.Dispose();
    }
}
