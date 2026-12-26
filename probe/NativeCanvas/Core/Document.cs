using System.Collections.Immutable;

namespace NativeCanvas.Core;

/// <summary>The pixels of one tile at one moment (snapshot.js): it never changes. RGBA, colours times alpha, the top row first.</summary>
public sealed class Snapshot(int w, int h)
{
    public int W { get; } = w;
    public int H { get; } = h;
    public uint? Solid { get; private set; }
    public byte[]? Raw { get; private set; }

    /// <summary>Still on the graphics card: reads it now, whatever it costs.</summary>
    public Action? Pending { get; set; }

    public bool IsEmpty => Solid == 0;

    public static Snapshot From(int w, int h, byte[] bytes) => new Snapshot(w, h).Settle(bytes);

    public Snapshot Settle(byte[] bytes)
    {
        Pending = null;
        var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bytes.AsSpan());
        if (words.ContainsAnyExcept(words[0])) Raw = bytes;
        else Solid = words[0];
        return this;
    }

    public byte[] Read()
    {
        Pending?.Invoke();
        if (Raw is { } raw) return raw;
        var bytes = new byte[W * H * 4];
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bytes.AsSpan()).Fill(Solid!.Value);
        return bytes;
    }
}

public sealed record Layer(string Id, string Name, string Blend, ImmutableDictionary<int, Snapshot> Tiles, double Opacity = 1, bool IsVisible = true);

/// <summary>A picture of layers, the lowest first. A step gives a new one that shares everything it did not touch.</summary>
public sealed record Document(int Width, int Height, ImmutableArray<Layer> Layers, string Active)
{
    public Layer ActiveLayer => Layers.First(l => l.Id == Active);

    public Document WithTiles(string id, Dictionary<int, Snapshot> tiles) =>
        this with { Layers = [.. Layers.Select(l => l.Id == id ? l with { Tiles = l.Tiles.SetItems(tiles) } : l)] };

    /// <summary>The picture of the measurement (speed-page.js): every layer full of noise, the lowest one opaque.</summary>
    public static Document Noise(int width, int height, int layers, params string[] modes)
    {
        var made = new Layer[layers];
        for (var l = 0; l < layers; l++)
        {
            var tiles = new System.Collections.Concurrent.ConcurrentDictionary<int, Snapshot>();
            var n = l;
            Parallel.ForEach(Core.Tiles.All(width, height), new ParallelOptions { MaxDegreeOfParallelism = 4 }, key =>
            {
                var r = Core.Tiles.Rect(key, width, height);
                var bytes = new byte[(int)r.W * (int)r.H * 4];
                var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bytes.AsSpan());
                var x = (uint)((key + 1) * 7919 + n * 104729);
                for (var i = 0; i < words.Length; i++)
                {
                    x = unchecked(x * 1664525 + 1013904223);
                    words[i] = n > 0 ? 0x80000000 | x & 0x7f7f7f : 0xff000000 | x & 0xffffff;
                }
                tiles[key] = Snapshot.From((int)r.W, (int)r.H, bytes);
            });
            made[l] = new Layer($"l{l}", $"Ebene {l + 1}", modes[l % modes.Length], tiles.ToImmutableDictionary());
        }
        return new Document(width, height, [.. made], made[layers >> 1].Id);
    }

    /// <summary>White paper and empty layers above it.</summary>
    public static Document Paper(int width, int height, int layers)
    {
        var white = Core.Tiles.All(width, height).ToImmutableDictionary(key => key, key =>
        {
            var r = Core.Tiles.Rect(key, width, height);
            var bytes = new byte[(int)r.W * (int)r.H * 4];
            Array.Fill(bytes, (byte)255);
            return Snapshot.From((int)r.W, (int)r.H, bytes);
        });
        var made = Enumerable.Range(0, layers).Select(l => new Layer($"l{l}", l == 0 ? "Hintergrund" : $"Ebene {l + 1}", "normal", l == 0 ? white : ImmutableDictionary<int, Snapshot>.Empty)).ToArray();
        return new Document(width, height, [.. made], made[^1].Id);
    }
}
