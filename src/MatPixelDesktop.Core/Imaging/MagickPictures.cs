#if MAGICK
using ImageMagick;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Core.Imaging;

/// <summary>HEIC and TIFF on Windows and Linux, with ImageMagick.</summary>
internal static class MagickPictures
{
    private static readonly Lazy<bool> Available = new(() =>
    {
        try
        {
            // A broken or hostile file must not take the memory of the computer.
            ResourceLimits.Memory = 2048UL * 1024 * 1024;
            ResourceLimits.Width = ResourceLimits.Height = 50_000;
            return true;
        }
        catch (Exception exception) when (exception is TypeInitializationException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException) { return false; }
    });

    public static bool IsAvailable => Available.Value;

    public static byte[] ToPng(byte[] content, string kind, int? longest)
    {
        if (!IsAvailable) throw new HostProblem(HostProblem.Unreadable);
        try
        {
            // The first page of a TIFF, the main picture of a HEIC. The format is given: the content never chooses another decoder.
            using var image = new MagickImage(content, new MagickReadSettings { Format = kind == "tiff" ? MagickFormat.Tiff : MagickFormat.Heic, FrameIndex = 0, FrameCount = 1 });
            image.AutoOrient();
            if (longest is { } size) image.Thumbnail(new MagickGeometry((uint)size, (uint)size) { Greater = true });
            if (image.GetColorProfile() is not null) image.TransformColorSpace(ColorProfiles.SRGB);
            else if (image.ColorSpace != ColorSpace.sRGB) image.ColorSpace = ColorSpace.sRGB;
            image.Strip();
            image.Depth = 8;
            image.Format = MagickFormat.Png32;
            // It only goes as far as the page: speed counts, not the size.
            image.Settings.SetDefine(MagickFormat.Png, "compression-level", "1");
            image.Settings.SetDefine(MagickFormat.Png, "compression-filter", "1");
            return image.ToByteArray();
        }
        catch (MagickException exception) { throw new HostProblem(HostProblem.Unreadable, exception); }
    }
}
#endif
