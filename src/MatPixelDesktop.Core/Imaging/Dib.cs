using System.Buffers.Binary;
using SkiaSharp;

namespace MatPixelDesktop.Core.Imaging;

/// <summary>The bitmaps of the Windows clipboard (CF_DIB, CF_DIBV5): a BMP file without its first 14 bytes.</summary>
public static class Dib
{
    private const int FileHeader = 14, InfoHeader = 40;

    /// <returns>Null when it is no bitmap.</returns>
    public static byte[]? ToPng(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < InfoHeader) return null;
        var header = BinaryPrimitives.ReadInt32LittleEndian(dib);
        var (bits, compression) = (BinaryPrimitives.ReadUInt16LittleEndian(dib[14..]), BinaryPrimitives.ReadInt32LittleEndian(dib[16..]));
        var colours = BinaryPrimitives.ReadInt32LittleEndian(dib[32..]);
        if (header < InfoHeader || header > dib.Length || colours is < 0 or > 256 && bits <= 8) return null;
        // Between the header and the pixels: the masks of the short header, then the palette.
        var pixels = header + (header == InfoHeader ? compression switch { 3 => 12, 6 => 16, _ => 0 } : 0) + (bits <= 8 ? (colours == 0 ? 1 << bits : colours) * 4 : 0);
        var file = new byte[FileHeader + dib.Length];
        (file[0], file[1]) = ((byte)'B', (byte)'M');
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), FileHeader + pixels);
        dib.CopyTo(file.AsSpan(FileHeader));
        using var codec = SKCodec.Create(new SKMemoryStream(file));
        if (codec is null) return null;
        using var bitmap = SKBitmap.Decode(codec, new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        if (bitmap is null) return null;
        // Many a program promises transparency and leaves it at nothing: then the whole picture is meant.
        if (IsAllClear(bitmap)) MakeOpaque(bitmap);
        return AsPng(bitmap);
    }

    /// <summary>For programs that know no PNG: 24 bits on white.</summary>
    public static byte[]? FromPng(byte[] png)
    {
        using var picture = SKBitmap.Decode(png);
        if (picture is null) return null;
        using var flat = new SKBitmap(new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(flat))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(picture, 0, 0);
        }
        var row = (flat.Width * 3 + 3) / 4 * 4;
        var size = InfoHeader + (long)row * flat.Height;
        if (size > int.MaxValue) return null;
        var dib = new byte[size];
        BinaryPrimitives.WriteInt32LittleEndian(dib, InfoHeader);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), flat.Width);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), flat.Height);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(14), 24);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(20), row * flat.Height);
        var source = flat.GetPixelSpan();
        for (var y = 0; y < flat.Height; y++)
        {
            var from = source.Slice(y * flat.RowBytes, flat.Width * 4);
            // The lowest line comes first.
            var to = dib.AsSpan(InfoHeader + (flat.Height - 1 - y) * row, row);
            for (var x = 0; x < flat.Width; x++) from.Slice(x * 4, 3).CopyTo(to[(x * 3)..]);
        }
        return dib;
    }

    public static byte[] AsPng(SKBitmap bitmap)
    {
        using var pixels = bitmap.PeekPixels();
        using var written = pixels.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 1));
        return written.ToArray();
    }

    private static bool IsAllClear(SKBitmap bitmap)
    {
        var pixels = bitmap.GetPixelSpan();
        for (var at = 3; at < pixels.Length; at += 4)
            if (pixels[at] != 0) return false;
        return true;
    }

    private static unsafe void MakeOpaque(SKBitmap bitmap)
    {
        var pixels = new Span<byte>((void*)bitmap.GetPixels(), bitmap.ByteCount);
        for (var at = 3; at < pixels.Length; at += 4) pixels[at] = 255;
    }
}
