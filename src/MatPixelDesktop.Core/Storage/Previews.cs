using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using MatPixelDesktop.Core.Imaging;

namespace MatPixelDesktop.Core.Storage;

/// <summary>Small pictures for the start page. What the editor has given comes first; for the other files they are made here and kept.</summary>
public sealed class Previews(string folder)
{
    /// <summary>A file larger than this is not read only for its picture.</summary>
    private const long Limit = 200L * 1024 * 1024;
    private const int KeptDays = 60;

    /// <summary>Null when there is none. Any thread, not the one of the window.</summary>
    public byte[]? Of(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) return null;
        var kept = Path.Combine(folder, "f-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{path}|{file.Length}|{file.LastWriteTimeUtc.Ticks}")))[..32].ToLowerInvariant() + ".png");
        if (File.Exists(kept)) return File.ReadAllBytes(kept);
        if (Make(file) is not { } picture) return null;
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(kept, picture);
        return picture;
    }

    private static byte[]? Make(FileInfo file)
    {
        var ending = file.Extension.ToLowerInvariant();
        if (ending is ".matpixel" or ".ora") return Inside(file.FullName);
        if (file.Length > Limit || ending == ".psd") return null;
        var content = File.ReadAllBytes(file.FullName);
        try { return Pictures.KindOf(content) is null ? Pictures.Smaller(content, Pictures.PreviewSize) : Pictures.ToPngAsync(content, default, Pictures.PreviewSize).GetAwaiter().GetResult(); }
        catch (HostProblem) { return null; }
    }

    /// <summary>Both formats are archives with a small picture in them.</summary>
    private static byte[]? Inside(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            if (archive.GetEntry("Thumbnails/thumbnail.png") is not { Length: > 0 and < 4 * 1024 * 1024 } entry) return null;
            using var stream = entry.Open();
            var content = new byte[entry.Length];
            stream.ReadExactly(content);
            return content;
        }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>Pictures nobody has looked at for a long time.</summary>
    public void CleanUp()
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("f-*.png"))
                if (file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-KeptDays)) file.Delete();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }
}
