namespace NativeCanvas.Core;

/// <summary>A rectangle in pixels of the picture or of the screen.</summary>
public readonly record struct Area(double X, double Y, double W, double H)
{
    public Area? With(Area other)
    {
        var (x, y) = (Math.Max(X, other.X), Math.Max(Y, other.Y));
        var (w, h) = (Math.Min(X + W, other.X + other.W) - x, Math.Min(Y + H, other.Y + other.H) - y);
        return w > 0 && h > 0 ? new Area(x, y, w, h) : null;
    }

    public Area Inflate(double by) => new(X - by, Y - by, W + 2 * by, H + 2 * by);

    /// <summary>Whole pixels that cover it.</summary>
    public Area Outward()
    {
        var (x, y) = (Math.Floor(X), Math.Floor(Y));
        return new Area(x, y, Math.Ceiling(X + W) - x, Math.Ceiling(Y + H) - y);
    }

    public static Area? Union(Area? a, Area? b)
    {
        if (a is not { } p) return b;
        if (b is not { } q) return a;
        var (x, y) = (Math.Min(p.X, q.X), Math.Min(p.Y, q.Y));
        return new Area(x, y, Math.Max(p.X + p.W, q.X + q.W) - x, Math.Max(p.Y + p.H, q.Y + q.H) - y);
    }
}

/// <summary>Where the picture is on the screen: Z screen pixels per pixel of the picture, its corner at X, Y (view.js).</summary>
public readonly record struct View(double Z, double X, double Y)
{
    public (double X, double Y) ToPicture(double x, double y) => ((x - X) / Z, (y - Y) / Z);

    public static View Fit(int width, int height, Area free)
    {
        var z = Math.Clamp(Math.Min(Math.Min(free.W / width, free.H / height), 1), 0.01, 64);
        return new View(z, Math.Round(free.X + (free.W - width * z) / 2), Math.Round(free.Y + (free.H - height * z) / 2));
    }

    public View ZoomAt(double z, double x, double y)
    {
        var to = Math.Clamp(z, 0.01, 64);
        var (px, py) = ToPicture(x, y);
        return new View(to, Math.Round(x - px * to), Math.Round(y - py * to));
    }
}

/// <summary>The grid of the picture: tiles of 512 x 512 pixels (tiles.js).</summary>
public static class Tiles
{
    public const int Size = 512, Stride = 1024;

    public static Area Rect(int key, int width, int height)
    {
        var (x, y) = (key % Stride * Size, key / Stride * Size);
        return new Area(x, y, Math.Min(Size, width - x), Math.Min(Size, height - y));
    }

    public static List<int> In(Area area, int width, int height)
    {
        var keys = new List<int>();
        if (area.With(new Area(0, 0, width, height)) is not { } r) return keys;
        var (x1, y1) = ((int)Math.Ceiling((r.X + r.W) / Size), (int)Math.Ceiling((r.Y + r.H) / Size));
        for (var ty = (int)Math.Floor(r.Y / Size); ty < y1; ty++)
            for (var tx = (int)Math.Floor(r.X / Size); tx < x1; tx++) keys.Add(ty * Stride + tx);
        return keys;
    }

    public static List<int> All(int width, int height) => In(new Area(0, 0, width, height), width, height);
}
