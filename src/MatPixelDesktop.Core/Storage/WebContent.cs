using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace MatPixelDesktop.Core.Storage;

/// <summary>
/// The files of MatPixel: what its server would deliver (below <c>wwwroot</c>), its texts and the source of the page. They are packed into this program;
/// <see cref="FolderVariable"/> takes them from a checkout of MatPixel instead, so that a change there is seen with the next reload.
/// </summary>
public abstract class WebContent : IDisposable
{
    public const string FolderVariable = "MATPIXEL_WEB";
    private const string Root = "wwwroot/";

    public static WebContent Find() => Environment.GetEnvironmentVariable(FolderVariable) is { Length: > 0 } folder ? new FolderContent(folder) : new PackedContent();

    /// <summary>The folder it comes from; null for the packed files.</summary>
    public virtual string? Folder => null;

    /// <summary>Every name below a folder of the source, "Resources/Texts/".</summary>
    public abstract IEnumerable<string> Below(string folder);
    /// <summary>Changes with the content of a file; null when there is none.</summary>
    protected abstract string? Tag(string name);
    protected abstract byte[]? Content(string name);

    /// <summary>A file the browser may ask for.</summary>
    public string? TagOf(string file) => file.Contains("..", StringComparison.Ordinal) ? null : Tag(Root + file);
    public byte[]? Read(string file) => Content(Root + file);

    /// <summary>A part of the source as text.</summary>
    public string Source(string name)
    {
        using var reader = new StreamReader(new MemoryStream(Content(name) ?? throw new InvalidDataException($"{name} is missing in MatPixel.")), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public virtual void Dispose() => GC.SuppressFinalize(this);

    private sealed class PackedContent : WebContent
    {
        private readonly ZipArchive _archive = new(Assembly.GetExecutingAssembly().GetManifestResourceStream("web.zip") ?? throw new InvalidOperationException("web.zip is not in the program."), ZipArchiveMode.Read);
        private readonly Dictionary<string, ZipArchiveEntry> _files;
        private readonly Lock _gate = new();

        public PackedContent() => _files = _archive.Entries.Where(entry => entry.Name.Length > 0).ToDictionary(entry => entry.FullName.Replace('\\', '/'), StringComparer.Ordinal);

        public override IEnumerable<string> Below(string folder) => _files.Keys.Where(name => name.StartsWith(folder, StringComparison.Ordinal));

        protected override string? Tag(string name) => _files.TryGetValue(name, out var entry) ? $"{entry.Crc32:x8}-{entry.Length:x}" : null;

        protected override byte[]? Content(string name)
        {
            if (!_files.TryGetValue(name, out var entry)) return null;
            // All entries share one stream.
            lock (_gate)
            {
                using var stream = entry.Open();
                var content = new byte[entry.Length];
                stream.ReadExactly(content);
                return content;
            }
        }

        public override void Dispose()
        {
            _archive.Dispose();
            base.Dispose();
        }
    }

    /// <param name="folder">The repository of MatPixel or its folder src/MatPixel.</param>
    private sealed class FolderContent(string folder) : WebContent
    {
        private readonly string _folder = new[] { folder, Path.Combine(folder, "src", "MatPixel") }.Select(Path.GetFullPath).FirstOrDefault(place => Directory.Exists(Path.Combine(place, "wwwroot")))
            ?? throw new DirectoryNotFoundException($"{FolderVariable}: there is no wwwroot in {folder}.");

        public override string? Folder => _folder;

        public override IEnumerable<string> Below(string folder) => Directory.Exists(Path.Combine(_folder, folder)) ? Directory.EnumerateFiles(Path.Combine(_folder, folder), "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(_folder, file).Replace('\\', '/')) : [];

        protected override string? Tag(string name) => FileOf(name) is { } file ? $"{file.LastWriteTimeUtc.Ticks:x}-{file.Length:x}" : null;
        protected override byte[]? Content(string name) => FileOf(name) is { } file ? File.ReadAllBytes(file.FullName) : null;

        private FileInfo? FileOf(string name)
        {
            var file = new FileInfo(Path.GetFullPath(Path.Combine(_folder, name)));
            return file.FullName.StartsWith(_folder + Path.DirectorySeparatorChar, StringComparison.Ordinal) && file.Exists ? file : null;
        }
    }
}
