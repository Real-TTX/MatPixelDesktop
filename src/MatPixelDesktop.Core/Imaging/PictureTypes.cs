namespace MatPixelDesktop.Core.Imaging;

/// <summary>The kinds of files MatPixel works with.</summary>
public static class PictureTypes
{
    public const string Own = ".matpixel";

    /// <summary>Every one but its own: Windows and macOS offer MatPixel for them under "Open with".</summary>
    public static IReadOnlyList<string> Others { get; } = [".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".avif", ".tif", ".tiff", ".heic", ".heif", ".psd", ".ora"];

    /// <summary>What the page may save as, with the ending and the words of the dialog.</summary>
    public static IReadOnlyDictionary<string, (string Ending, string Name)> Written { get; } = new Dictionary<string, (string, string)>
    {
        ["matpixel"] = (Own, "MatPixel"), ["png"] = (".png", "PNG"), ["jpg"] = (".jpg", "JPG"), ["webp"] = (".webp", "WebP"), ["psd"] = (".psd", "Photoshop"), ["ora"] = (".ora", "OpenRaster")
    };

    public static bool IsPicture(string file) => Path.GetExtension(file) is { Length: > 1 } ending && (ending.Equals(Own, StringComparison.OrdinalIgnoreCase) || Others.Contains(ending, StringComparer.OrdinalIgnoreCase));
}
