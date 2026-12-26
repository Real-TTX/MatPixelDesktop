using System.Buffers;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Places;

namespace MatPixelDesktop.Core.Storage;

/// <summary>
/// The files the page works with. It only ever sees a name (<see cref="PictureFile.Id"/>) for a path, and that name stays. Every file carries a stamp, so nothing that somebody else has
/// written in the meantime (another program, another computer at the same NAS) is overwritten without a question. What goes wrong is a <see cref="HostProblem"/>.
/// The files of the connections are in FileStore.Places.cs: the page works with them in the same way.
/// </summary>
public sealed partial class FileStore(string indexFile, string previewFolder, TimeProvider time, Connections connections)
{
    private const int Kept = 1000, Attempts = 6;
    private const string Unfinished = ".matpixel-new";
    /// <summary>A share that does not answer for so long is away.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private readonly JsonFile<FileIndex> _index = new(indexFile);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();
    private readonly ConcurrentDictionary<string, bool> _swept = new();

    /// <summary>Told what this program has just written, before anybody else can look at the file.</summary>
    public event Action<PictureFile>? Written;

    /// <summary>The list of the start page is different now. Any thread.</summary>
    public event Action? RecentChanged;

    // ---------------------------------------------------------------------------------------- names

    /// <summary>The name of a path; the same one every time.</summary>
    public string IdOf(string path)
    {
        var full = Normal(path);
        if (_index.Read().Files.FirstOrDefault(IsSame) is { } known) return known.Id;
        var id = NewId();
        var index = _index.Update(index => index.Files.Any(IsSame) ? index : index with { Files = Shorten([.. index.Files, new KnownFile(id, full) { Seen = time.GetUtcNow() }]) });
        return index.Files.First(IsSame).Id;

        bool IsSame(KnownFile file) => file.Place is null && file.Path.Equals(full, PathComparison);
    }

    private static string NewId() => "k" + RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyz234567", 15);

    public string PathOf(string id) => Find(id).Path;

    private KnownFile Find(string id) => _index.Read().Files.FirstOrDefault(file => file.Id == id) ?? throw new HostProblem(HostProblem.Gone);

    /// <summary>A Mac writes "ä" in two ways, and both are the same file.</summary>
    private static string Normal(string path)
    {
        var full = Path.GetFullPath(path);
        return OperatingSystem.IsMacOS() ? full.Normalize() : full;
    }

    /// <summary>What nobody has asked for the longest goes first.</summary>
    private static IReadOnlyList<KnownFile> Shorten(IReadOnlyList<KnownFile> files) => files.Count <= Kept ? files : [.. files.OrderByDescending(file => file.Seen).Take(Kept)];

    private KnownFile Keep(string id, Func<KnownFile, KnownFile> change)
    {
        var before = Find(id);
        if (change(before) == before) return before;
        return _index.Update(index => index with { Files = [.. index.Files.Select(file => file.Id == id ? change(file) : file)] }).Files.First(file => file.Id == id);
    }

    // ---------------------------------------------------------------------------------------- looking

    /// <summary>What somebody opens by its path: a picture, or the order of another program with its photo.</summary>
    public async Task<PictureFile> OpenAsync(string path, CancellationToken cancellation = default)
    {
        if (!PhotoOrder.IsOrder(path)) return await OpenKnownAsync(IdOf(path), cancellation);
        PhotoOrder order;
        try { order = await Task.Run(() => PhotoOrder.Read(Path.GetFullPath(path)), cancellation).WaitAsync(Patience, cancellation); }
        catch (TimeoutException exception) { throw new HostProblem(HostProblem.Away, exception); }
        var id = IdOf(order.Photo);
        Keep(id, file => file with { Edit = order.Edit });
        return await DescribeAsync(id, cancellation);
    }

    /// <summary>A file of the start page once more; one that is gone leaves the list.</summary>
    public async Task<PictureFile> OpenKnownAsync(string id, CancellationToken cancellation = default)
    {
        try { return await DescribeAsync(id, cancellation); }
        catch (HostProblem problem) when (problem.Code == HostProblem.Gone)
        {
            if (_index.Read().Files.Any(file => file.Id == id)) Leave(id);
            throw;
        }
    }

    /// <summary>The file as it is on the disk now.</summary>
    public Task<PictureFile> DescribeAsync(string id, CancellationToken cancellation = default) => Find(id).Place is not null ? DescribeThereAsync(id, cancellation) : LockedAsync(id, known => Describe(Look(known)), cancellation);

    /// <summary>As <see cref="DescribeAsync"/>, for a file that need not be there: then its stamp is empty.</summary>
    public async Task<PictureFile> DescribeNewAsync(string path, CancellationToken cancellation = default)
    {
        var id = IdOf(path);
        try { return await DescribeAsync(id, cancellation); }
        catch (HostProblem problem) when (problem.Code == HostProblem.Gone) { return Describe(Find(id) with { Stamp = "", Size = 0 }); }
    }

    private PictureFile Describe(KnownFile file) => file.Place is { } place ? DescribeThere(file, place) : new(file.Id, file.Name, file.Edit?.Place is { Length: > 0 } album ? album : FolderName(file.Path), file.Stamp, file.Size) { Edit = EditOf(file) };

    /// <summary>"Bilder", and on a NAS "Bilder auf server".</summary>
    internal static string FolderName(string path)
    {
        var folder = Path.GetDirectoryName(path) ?? path;
        var name = Path.GetFileName(folder) is { Length: > 0 } last ? last : folder;
        var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return OperatingSystem.IsWindows() && path.StartsWith(@"\\", StringComparison.Ordinal) && parts.Length > 2 ? T($"{(parts.Length == 3 ? parts[1] : name)} auf {parts[0]}", $"{(parts.Length == 3 ? parts[1] : name)} on {parts[0]}") : name;
    }

    /// <summary>Compares the disk with what is known and gives the file a new stamp when its content is another one.</summary>
    private KnownFile Look(KnownFile known)
    {
        var (size, written) = Stat(known.Path);
        if (known.Stamp.Length > 0 && known.Size == size && known.Written == written) return known;
        // Copied back, synchronised or only touched: with the same content it is still the same file.
        var isSame = known.Stamp.Length > 0 && known.Hash.Length > 0 && known.Size == size && HashOf(known.Path) == known.Hash;
        return Keep(known.Id, file => file with { Size = size, Written = written, Stamp = isSame ? known.Stamp : StampOf(size, written), Hash = isSame ? known.Hash : "", Seen = time.GetUtcNow() });
    }

    private static string StampOf(long size, DateTime written) => $"{size:x}-{written.Ticks:x}";

    private static (long Size, DateTime Written) Stat(string path)
    {
        // Unlike File.Exists it says why.
        if (File.GetAttributes(path).HasFlag(FileAttributes.Directory)) throw new FileNotFoundException(path);
        var info = new FileInfo(TargetOf(path));
        return (info.Length, info.LastWriteTimeUtc);
    }

    /// <summary>The file itself when the path is only a link to it.</summary>
    private static string TargetOf(string path) => new FileInfo(path) is { LinkTarget: not null } link ? link.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path : path;

    private static string HashOf(string path)
    {
        using var stream = OpenShared(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>Also a file another program has open.</summary>
    private static FileStream OpenShared(string path) => new(path, new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.ReadWrite | FileShare.Delete, BufferSize = 0, Options = FileOptions.Asynchronous | FileOptions.SequentialScan });

    // ---------------------------------------------------------------------------------------- reading

    /// <summary>Gives the content away piece by piece.</summary>
    /// <param name="begin">Told what comes, before the first piece.</param>
    /// <param name="isUsed">False when somebody only looks at it: then it does not go to the top of the start page.</param>
    public async Task ReadAsync(string id, Func<PictureFile, Stream> begin, CancellationToken cancellation, bool isUsed = true)
    {
        if (Find(id).Place is not null)
        {
            await ReadThereAsync(id, begin, isUsed, cancellation);
            return;
        }
        var known = await LockedAsync(id, Look, cancellation);
        // The photo of an order lies in a folder that will be gone: nothing for the start page.
        isUsed &= known.Edit is null;
        FileStream source;
        try { source = await Task.Run(() => OpenShared(known.Path), cancellation).WaitAsync(Patience, cancellation); }
        catch (Exception exception) when (exception is not OperationCanceledException) { throw HostProblem.From(exception, known.Path); }
        await using (source)
        {
            var target = begin(Describe(known) with { Size = source.Length });
            var hash = await CopyAsync(source, target, known.Path, cancellation);
            // Only the content that belongs to this stamp says later whether it is still the same.
            await LockedAsync(id, now =>
            {
                var (size, written) = Stat(now.Path);
                return Keep(id, file => file with
                {
                    Hash = file.Stamp == known.Stamp && size == known.Size && written == known.Written ? hash : file.Hash,
                    Used = isUsed ? time.GetUtcNow() : file.Used, Seen = time.GetUtcNow()
                });
            }, cancellation);
        }
        if (isUsed) RecentChanged?.Invoke();
    }

    public async Task<byte[]> ReadAllAsync(string id, CancellationToken cancellation, bool isUsed = true)
    {
        // As large as the file from the beginning: a photo of some hundred megabytes is not there twice.
        MemoryStream content = null!;
        await ReadAsync(id, file => content = new MemoryStream((int)Math.Clamp(file.Size, 0, Array.MaxLength)), cancellation, isUsed);
        return content.Length == content.Capacity ? content.GetBuffer() : content.ToArray();
    }

    private static async Task<string> CopyAsync(Stream source, Stream target, string path, CancellationToken cancellation)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(1 << 20);
        try
        {
            while (true)
            {
                int count;
                try { count = await source.ReadAsync(buffer, cancellation); }
                catch (IOException exception) when (source is FileStream) { throw HostProblem.From(exception, path); }
                if (count == 0) return Convert.ToHexString(hash.GetHashAndReset());
                hash.AppendData(buffer, 0, count);
                await target.WriteAsync(buffer.AsMemory(0, count), cancellation);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    // ---------------------------------------------------------------------------------------- writing

    /// <summary>
    /// Writes the file into a new one beside it, which then takes its place: whatever happens on the way, there is always one whole file. <paramref name="stamp"/> is the one the page
    /// knows, empty for a file that was not there, "*" to write in every case.
    /// </summary>
    /// <param name="length">Of the content; null when nobody knows.</param>
    public async Task<PictureFile> WriteAsync(string id, Stream content, string stamp, CancellationToken cancellation, long? length = null)
    {
        var file = Find(id);
        // The photo of another app stays as it is: it gets a copy (SaveCopyAsync).
        if (file.Edit is not null) throw new HostProblem(HostProblem.Denied);
        return file.Place is not null ? await WriteThereAsync(id, content, length, stamp, cancellation) : await WriteHereAsync(id, content, stamp, cancellation);
    }

    private async Task<PictureFile> WriteHereAsync(string id, Stream content, string stamp, CancellationToken cancellation)
    {
        var gate = _gates.GetOrAdd(id, _ => new SemaphoreSlim(1));
        await gate.WaitAsync(cancellation);
        string? beside = null;
        var path = PathOf(id);
        try
        {
            var target = await Task.Run(() => { Check(id, stamp); return TargetOf(path); }, cancellation).WaitAsync(Patience, cancellation);
            beside = Beside(target);
            var hash = "";
            await WriteWholeAsync(beside, async stream => hash = await CopyAsync(content, stream, path, cancellation));
            var file = await Task.Run(() =>
            {
                // It took a while: somebody else may have been faster.
                Check(id, stamp);
                Replace(beside, target);
                var (size, written) = Stat(path);
                return Describe(Keep(id, known => known with { Size = size, Written = written, Stamp = StampOf(size, written) == known.Stamp && known.Hash != hash ? StampOf(size, written) + "-" + hash[..8] : StampOf(size, written), Hash = hash, Used = time.GetUtcNow(), Seen = time.GetUtcNow() }));
            }, CancellationToken.None);
            beside = null;
            if (_swept.TryAdd(Path.GetDirectoryName(target)!, true)) _ = Task.Run(() => Sweep(Path.GetDirectoryName(target)!), CancellationToken.None);
            Written?.Invoke(file);
            RecentChanged?.Invoke();
            return file;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TimeoutException or System.Security.SecurityException) { throw HostProblem.From(exception, path); }
        finally
        {
            if (beside is not null) Forget(beside);
            gate.Release();
        }
    }

    private static string Beside(string target) => Path.Combine(Path.GetDirectoryName(target)!, $".{Guid.NewGuid():N}{Unfinished}");

    private static async Task WriteWholeAsync(string beside, Func<Stream, Task> write)
    {
        await using var stream = new FileStream(beside, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, BufferSize = 0, Options = FileOptions.Asynchronous });
        await write(stream);
        stream.Flush(flushToDisk: true);
    }

    /// <summary>A file that is there as a whole or not at all, whatever has been there before.</summary>
    internal static async Task PlaceAsync(string target, Func<Stream, Task> write, CancellationToken cancellation)
    {
        var beside = Beside(target);
        try
        {
            await WriteWholeAsync(beside, write);
            cancellation.ThrowIfCancellationRequested();
            await Task.Run(() => Replace(beside, target), CancellationToken.None);
        }
        catch
        {
            Forget(beside);
            throw;
        }
    }

    private void Check(string id, string stamp)
    {
        if (stamp == "*") return;
        KnownFile now;
        try { now = Look(Find(id)); }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            if (stamp.Length == 0 && HostProblem.From(exception, PathOf(id)).Code == HostProblem.Gone) return;
            throw;
        }
        if (now.Stamp != stamp) throw new HostProblem(HostProblem.Changed, file: Describe(now));
    }

    /// <summary>Virus scanners, the preview of the Explorer and others hold a file for a moment.</summary>
    private static void Replace(string beside, string target)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (!File.Exists(target)) File.Move(beside, target);
                else if (OperatingSystem.IsWindows()) ReplaceOnWindows(beside, target);
                else
                {
                    File.SetUnixFileMode(beside, File.GetUnixFileMode(target));
                    File.Move(beside, target, overwrite: true);
                }
                return;
            }
            catch (IOException exception) when (attempt < Attempts && (!OperatingSystem.IsWindows() || (exception.HResult & 0xFFFF) is 32 or 33 or 1175 or 1224)) { Thread.Sleep(150 * attempt); }
        }
    }

    /// <summary>The way that keeps the rights of the old file; many a NAS does not know it.</summary>
    private static void ReplaceOnWindows(string beside, string target)
    {
        // Moving over it would ask nobody.
        if (File.GetAttributes(target).HasFlag(FileAttributes.ReadOnly)) throw new UnauthorizedAccessException(target);
        try { File.Replace(beside, target, null, ignoreMetadataErrors: true); }
        catch (Exception exception) when (exception is IOException and not FileNotFoundException && (exception.HResult & 0xFFFF) is 1 or 50 or 87 or 1175 or 1176 or 1177 or 120) { File.Move(beside, target, overwrite: true); }
    }

    /// <summary>What a power cut has left of an earlier save.</summary>
    private static void Sweep(string folder)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*" + Unfinished))
                if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-1)) Forget(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private static void Forget(string file)
    {
        try { File.Delete(file); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>One at a time for a file; the disk is asked on another thread and not for ever.</summary>
    private async Task<T> LockedAsync<T>(string id, Func<KnownFile, T> work, CancellationToken cancellation)
    {
        var path = PathOf(id);
        var gate = _gates.GetOrAdd(id, _ => new SemaphoreSlim(1));
        await gate.WaitAsync(cancellation);
        // The gate opens when the disk has answered, also when nobody waits for it any more.
        var asked = Task.Run(() =>
        {
            try { return work(Find(id)); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException) { throw HostProblem.From(exception, path); }
            finally { gate.Release(); }
        }, CancellationToken.None);
        try { return await asked.WaitAsync(Patience, cancellation); }
        catch (TimeoutException exception) { throw new HostProblem(HostProblem.Away, exception); }
    }

    // ---------------------------------------------------------------------------------------- the start page

    /// <summary>What the person has opened or saved, the last one first. Whether the files are still there nobody has asked.</summary>
    public IReadOnlyList<KnownFile> Recent(int count) => [.. _index.Read().Files.Where(file => file.Used is not null).OrderByDescending(file => file.Used).Take(count)];

    /// <summary>Takes a file from the list; the file itself stays where it is.</summary>
    public void Leave(string id)
    {
        Keep(id, file => file with { Used = null });
        Forget(PreviewOf(id));
        RecentChanged?.Invoke();
    }

    public void LeaveAll()
    {
        foreach (var file in Recent(int.MaxValue)) Forget(PreviewOf(file.Id));
        _index.Update(index => index with { Files = [.. index.Files.Select(file => file with { Used = null })] });
        RecentChanged?.Invoke();
    }

    public string PreviewOf(string id) => Path.Combine(previewFolder, id + ".png");

    public void SavePreview(string id, byte[] png)
    {
        Find(id);
        Directory.CreateDirectory(previewFolder);
        File.WriteAllBytes(PreviewOf(id) + ".new", png);
        File.Move(PreviewOf(id) + ".new", PreviewOf(id), overwrite: true);
        RecentChanged?.Invoke();
    }
}
