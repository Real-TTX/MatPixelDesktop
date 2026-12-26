using MatPixelDesktop.Core.Imaging;
using MatPixelDesktop.Core.Storage;
using SkiaSharp;
using Xunit;

namespace MatPixelDesktop.Tests;

public sealed class PictureTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    private static void IsRedLeftAndBlueRight(byte[] png, int width, int height)
    {
        using var picture = Sample.Read(png);
        Assert.Equal((width, height), (picture.Width, picture.Height));
        var (left, right) = (picture.GetPixel(width / 4, height / 2), picture.GetPixel(width * 3 / 4, height / 2));
        Assert.True(left is { Red: > 200, Green: < 60, Blue: < 60 }, $"left {left}");
        Assert.True(right is { Red: < 60, Green: < 60, Blue: > 200 }, $"right {right}");
    }

    [Fact]
    public async Task A_TIFF_becomes_a_PNG_also_when_it_lies_on_its_side()
    {
        IsRedLeftAndBlueRight(await Pictures.ToPngAsync(Tiff(orientation: 1), default), 40, 20);
        // Stored with red at the top; "turn it by 90° to the left" brings red to the left.
        IsRedLeftAndBlueRight(await Pictures.ToPngAsync(Tiff(orientation: 8, isUpright: true), default), 40, 20);
        using var small = Sample.Read(await Pictures.ToPngAsync(Tiff(orientation: 1), default, longest: 10));
        Assert.Equal((10, 5), (small.Width, small.Height));
    }

    [Fact]
    public async Task A_HEIC_becomes_a_PNG()
    {
        if (!File.Exists(Fixture("photo.heic"))) return;
        IsRedLeftAndBlueRight(await Pictures.ToPngAsync(File.ReadAllBytes(Fixture("photo.heic")), default), 256, 128);
    }

    [Fact]
    public async Task Nothing_else_reaches_the_big_decoders()
    {
        foreach (var content in new[] { Sample.Png(), "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray(), "push graphic-context viewbox 0 0 640 480"u8.ToArray(), [], "II*\0 and nothing behind"u8.ToArray() })
            Assert.Equal(HostProblem.Unreadable, (await Assert.ThrowsAsync<HostProblem>(() => Pictures.ToPngAsync(content, default))).Code);
    }

    [Fact]
    public void WebP_with_and_without_loss_keeps_what_is_clear()
    {
        using var bitmap = new SKBitmap(8, 8, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        for (var at = 0; at < 64; at++) bitmap.SetPixel(at % 8, at / 8, new SKColor((byte)(at * 4), 100, 50, (byte)(at < 32 ? 0 : 128)));
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var exact = Sample.Read(Pictures.Encode(png.ToArray(), "webp", 100));
        Assert.Equal(0, exact.GetPixel(0, 0).Alpha);
        Assert.Equal(128, exact.GetPixel(4, 6).Alpha);
        Assert.True(Pictures.Encode(Sample.Png(400, 400), "webp", 10).Length > 50);
        Assert.Throws<HostProblem>(() => Pictures.Encode(Sample.Png(), "bmp", 90));
    }

    [Fact]
    public void The_bitmap_of_the_clipboard_goes_there_and_back()
    {
        var dib = Dib.FromPng(Sample.Png(41, 20))!;
        Assert.Equal(40, BitConverter.ToInt32(dib));
        using (var back = Sample.Read(Dib.ToPng(dib)!))
        {
            Assert.Equal((41, 20), (back.Width, back.Height));
            Assert.Equal(SKColors.Red, back.GetPixel(0, 0));
            Assert.Equal(SKColors.Blue, back.GetPixel(40, 19));
        }

        // As a screenshot often comes: 32 bits, and the fourth byte of every pixel is nothing.
        var shot = new byte[40 + 2 * 1 * 4];
        BitConverter.TryWriteBytes(shot, 40);
        BitConverter.TryWriteBytes(shot.AsSpan(4), 2);
        BitConverter.TryWriteBytes(shot.AsSpan(8), 1);
        BitConverter.TryWriteBytes(shot.AsSpan(12), (short)1);
        BitConverter.TryWriteBytes(shot.AsSpan(14), (short)32);
        shot[40 + 2] = 255; // red
        shot[44] = 255; // blue
        using (var picture = Sample.Read(Dib.ToPng(shot)!)) Assert.Equal((SKColors.Red, SKColors.Blue), (picture.GetPixel(0, 0), picture.GetPixel(1, 0)));

        // Version 5 with real transparency.
        var clear = new byte[124 + 4];
        BitConverter.TryWriteBytes(clear, 124);
        BitConverter.TryWriteBytes(clear.AsSpan(4), 1);
        BitConverter.TryWriteBytes(clear.AsSpan(8), 1);
        BitConverter.TryWriteBytes(clear.AsSpan(12), (short)1);
        BitConverter.TryWriteBytes(clear.AsSpan(14), (short)32);
        BitConverter.TryWriteBytes(clear.AsSpan(16), 3);
        BitConverter.TryWriteBytes(clear.AsSpan(40), 0x00FF0000u);
        BitConverter.TryWriteBytes(clear.AsSpan(44), 0x0000FF00u);
        BitConverter.TryWriteBytes(clear.AsSpan(48), 0x000000FFu);
        BitConverter.TryWriteBytes(clear.AsSpan(52), 0xFF000000u);
        (clear[126], clear[127]) = (255, 128);
        using (var picture = Sample.Read(Dib.ToPng(clear)!)) Assert.Equal((255, 128), (picture.GetPixel(0, 0).Red, picture.GetPixel(0, 0).Alpha));
        Assert.Null(Dib.ToPng([1, 2, 3]));
    }

    /// <summary>A small TIFF by hand: 8 bits a colour, no compression, one strip.</summary>
    private static byte[] Tiff(short orientation, bool isUpright = false)
    {
        var (width, height) = isUpright ? (20, 40) : (40, 20);
        var pixels = new byte[width * height * 3];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++) pixels[(y * width + x) * 3 + ((isUpright ? y < height / 2 : x < width / 2) ? 0 : 2)] = 255;
        using var file = new MemoryStream();
        using var write = new BinaryWriter(file);
        (short Tag, short Type, int Count, int Value)[] entries =
        [
            (256, 3, 1, width), (257, 3, 1, height), (258, 3, 3, 8 + pixels.Length), (259, 3, 1, 1), (262, 3, 1, 2), (273, 4, 1, 8), (274, 3, 1, orientation), (277, 3, 1, 3), (278, 3, 1, height), (279, 4, 1, pixels.Length)
        ];
        write.Write("II*\0"u8);
        write.Write(8 + pixels.Length + 8);
        write.Write(pixels);
        foreach (var bits in new short[] { 8, 8, 8, 0 }) write.Write(bits);
        write.Write((short)entries.Length);
        foreach (var (tag, type, count, value) in entries)
        {
            write.Write(tag);
            write.Write(type);
            write.Write(count);
            write.Write(value);
        }
        write.Write(0);
        write.Flush();
        return file.ToArray();
    }
}
