using MatPixelDesktop.Core.Storage;
using SkiaSharp;

namespace MatPixelDesktop.Core.Imaging;

/// <summary>What the browser of the page cannot do: reading HEIC and TIFF, writing WebP. And small pictures for the start page.</summary>
public static class Pictures
{
    /// <summary>The preview of a file is at most this large.</summary>
    public const int PreviewSize = 320;
    /// <summary>One at a time: a photo of a camera takes some hundred megabytes while it is turned into a PNG.</summary>
    private static readonly SemaphoreSlim Heavy = new(1);

    public static IReadOnlyList<string> Reads { get; } =
#if WINDOWS
        MagickPictures.IsAvailable ? ["heic", "heif", "tif", "tiff"] : [];
#else
        OperatingSystem.IsMacOS() ? ["heic", "heif", "tif", "tiff"] : [];
#endif

    public static IReadOnlyList<string> Writes { get; } = ["webp"];

    /// <summary>A HEIC or TIFF as a PNG: turned the way the camera held it, its colours in sRGB.</summary>
    public static async Task<byte[]> ToPngAsync(byte[] content, CancellationToken cancellation, int? longest = null)
    {
        await Heavy.WaitAsync(cancellation);
        try { return await Task.Run(() => ToPng(content, longest), cancellation); }
        finally { Heavy.Release(); }
    }

    private static byte[] ToPng(byte[] content, int? longest)
    {
        // By the content and not by the name: nothing but these two reaches the big decoders.
        var kind = KindOf(content) ?? throw new HostProblem(HostProblem.Unreadable);
#if WINDOWS
        return MagickPictures.ToPng(content, kind, longest);
#else
        return OperatingSystem.IsMacOS() ? MacPictures.ToPng(content, longest) : throw new HostProblem(HostProblem.Unreadable, new PlatformNotSupportedException(kind));
#endif
    }

    /// <summary>"image/png" and the like for what every browser shows; null for everything else.</summary>
    internal static string? TypeOf(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])) return "image/png";
        if (content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return "image/jpeg";
        if (content.StartsWith("GIF8"u8)) return "image/gif";
        return content.Length > 12 && content.StartsWith("RIFF"u8) && content[8..12].SequenceEqual("WEBP"u8) ? "image/webp" : null;
    }

    /// <summary>"tiff", "heic" or null.</summary>
    internal static string? KindOf(ReadOnlySpan<byte> content)
    {
        if (content.Length < 16) return null;
        if (content[..4].SequenceEqual("II*\0"u8) || content[..4].SequenceEqual("MM\0*"u8) || content[..4].SequenceEqual("II+\0"u8) || content[..4].SequenceEqual("MM\0+"u8)) return "tiff";
        if (!content[4..8].SequenceEqual("ftyp"u8)) return null;
        ReadOnlySpan<string> brands = ["heic", "heix", "heim", "heis", "hevc", "hevx", "mif1", "msf1"];
        return brands.Contains(System.Text.Encoding.ASCII.GetString(content[8..12])) ? "heic" : null;
    }

    /// <summary>A PNG in a format the browser does not write. A quality of 100 loses nothing.</summary>
    public static byte[] Encode(byte[] png, string type, int quality)
    {
        if (type != "webp") throw new HostProblem(HostProblem.Unreadable, new NotSupportedException(type));
        using var codec = SKCodec.Create(new SKMemoryStream(png)) ?? throw new HostProblem(HostProblem.Unreadable);
        using var bitmap = SKBitmap.Decode(codec, new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul, SKColorSpace.CreateSrgb())) ?? throw new HostProblem(HostProblem.Unreadable);
        using var pixels = bitmap.PeekPixels();
        // 16383 pixels are the most a WebP can have on a side.
        using var written = pixels.Encode(quality >= 100 ? new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 40) : new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, Math.Clamp(quality, 1, 99)));
        return written?.ToArray() ?? throw new HostProblem(HostProblem.Failed);
    }

    /// <summary>The picture with its longest side at most <paramref name="longest"/>, as a PNG; null for something that is none.</summary>
    public static byte[]? Smaller(byte[] content, int longest)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(content));
        if (codec is null) return null;
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        // JPEG gives away an eighth, a quarter or a half of itself for little work.
        var near = codec.GetScaledDimensions(Math.Min(1f, longest / (float)Math.Max(width, height)));
        using var bitmap = SKBitmap.Decode(codec, new SKImageInfo(near.Width, near.Height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        if (bitmap is null) return null;
        using var upright = Turned(bitmap, codec.EncodedOrigin);
        var scale = Math.Min(1f, longest / (float)Math.Max(upright.Width, upright.Height));
        using var small = scale < 1 ? upright.Resize(new SKImageInfo(Math.Max(1, (int)(upright.Width * scale)), Math.Max(1, (int)(upright.Height * scale))), SKFilterQuality.Medium) : upright;
        using var written = small.Encode(SKEncodedImageFormat.Png, 100);
        return written.ToArray();
    }

    /// <summary>A photo as the camera held it.</summary>
    private static SKBitmap Turned(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default) return bitmap;
        var (width, height) = (bitmap.Width, bitmap.Height);
        var isAcross = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var turned = new SKBitmap(isAcross ? height : width, isAcross ? width : height, bitmap.ColorType, bitmap.AlphaType);
        using var canvas = new SKCanvas(turned);
        canvas.SetMatrix(origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, width, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, width, 0, -1, height, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, height, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, height, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, height, -1, 0, width, 0, 0, 1),
            _ => new SKMatrix(0, 1, 0, -1, 0, width, 0, 0, 1)
        });
        canvas.DrawBitmap(bitmap, 0, 0);
        return turned;
    }
}
