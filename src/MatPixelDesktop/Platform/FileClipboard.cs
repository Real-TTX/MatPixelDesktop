using MatPixelDesktop.Core.Imaging;

namespace MatPixelDesktop.Platform;

/// <summary>A picture somebody has copied as a file.</summary>
internal static class FileClipboard
{
    public static async Task<byte[]?> ReadAsync(string file)
    {
        try
        {
            var content = await File.ReadAllBytesAsync(file);
            return Path.GetExtension(file).ToLowerInvariant() is ".heic" or ".heif" or ".tif" or ".tiff" ? await Pictures.ToPngAsync(content, default) : await Task.Run(() => Pictures.Smaller(content, int.MaxValue));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Core.Storage.HostProblem) { return null; }
    }
}
