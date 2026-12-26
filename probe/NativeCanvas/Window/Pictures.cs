using System.Collections.Immutable;
using NativeCanvas.Core;
using SkiaSharp;

namespace NativeCanvas.Window;

internal static class Pictures
{
    /// <summary>A picture as the lowest layer, with three empty ones above it.</summary>
    public static Document? Load(Stream stream)
    {
        using var data = SKData.Create(stream);
        using var picture = SKBitmap.Decode(data);
        if (picture is null) return null;
        using var ours = picture.Copy(SKColorType.Rgba8888);
        var (w, h, row, bytes) = (ours.Width, ours.Height, ours.RowBytes, ours.GetPixelSpan().ToArray());
        var tiles = Core.Tiles.All(w, h).ToImmutableDictionary(key => key, key =>
        {
            var t = Core.Tiles.Rect(key, w, h);
            var tile = new byte[(int)t.W * (int)t.H * 4];
            for (var y = 0; y < (int)t.H; y++) bytes.AsSpan(((int)t.Y + y) * row + (int)t.X * 4, (int)t.W * 4).CopyTo(tile.AsSpan(y * (int)t.W * 4));
            return Snapshot.From((int)t.W, (int)t.H, tile);
        });
        var paper = Document.Paper(w, h, 4);
        return paper with { Layers = [paper.Layers[0] with { Name = "Foto", Tiles = tiles }, .. paper.Layers[1..]] };
    }
}
