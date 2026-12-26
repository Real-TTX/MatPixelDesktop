using System.Diagnostics;

namespace NativeCanvas.Core;

/// <summary>The measurement of the web editor (speed-page.js) and its pictures to compare with, without a window.</summary>
public static class Measure
{
    private static readonly string[] Modes = ["normal", "multiply", "overlay", "softLight"];

    public static Dictionary<string, object> Speed(Gl gl, int layers, int width = 6000, int height = 4000, int cw = 1920, int ch = 1080, int frames = 60)
    {
        using var gpu = new Gpu(gl);
        var engine = new Engine(gpu);
        var document = Document.Noise(width, height, layers, Modes);
        engine.Show(document);
        var screen = gpu.Target("screen", cw, ch);
        void Frame()
        {
            engine.Frame(screen.Frame, cw, ch);
            gpu.Sync(screen.Frame);
        }
        var fit = Math.Min((double)cw / width, (double)ch / height);
        var made = new Dictionary<string, object> { ["card"] = gl.Card, ["gl"] = gl.Version, ["picture"] = $"{width} x {height}", ["layers"] = layers, ["canvas"] = $"{cw} x {ch}" };
        var clock = new Stopwatch();
        foreach (var (name, v) in new[] { ("fit", new View(fit, 0, 0)), ("full", new View(1, -1500, -1200)) })
        {
            engine.View = v;
            clock.Restart();
            Frame();
            made["first " + name] = Math.Round(clock.Elapsed.TotalMilliseconds, 1);
            var (x, y, dx, dy) = ((cw * 0.2 - v.X) / v.Z, (ch * 0.4 - v.Y) / v.Z, 14 / v.Z, 6 / v.Z);
            var before = Pixel(gpu, engine.Document!, x + 20 * dx, y + 20 * dy);
            var times = new List<double>();
            engine.Begin(new Brush(200, 0.6, 0.8) { Colour = (1, 0.33f, 0.44f) }, new PenPoint(x, y));
            Frame();
            for (var i = 1; i <= frames; i++)
            {
                clock.Restart();
                engine.Move(Enumerable.Range(1, 4).Select(k => new PenPoint(x + (i - 1 + k / 4.0) * dx, y + (i - 1 + k / 4.0) * dy)));
                Frame();
                times.Add(clock.Elapsed.TotalMilliseconds);
                gpu.Poll();
            }
            clock.Restart();
            engine.End();
            Frame();
            var end = clock.Elapsed.TotalMilliseconds;
            // The stroke has to be in the picture, else nothing was measured.
            if (before == Pixel(gpu, engine.Document!, x + 20 * dx, y + 20 * dy)) throw new InvalidOperationException("nothing was drawn");
            made["paint " + name] = Stats(times) + $", under 16.7 ms {times.Count(t => t < 16.7) * 100 / times.Count} %, end {end:0.0}";
            var moves = new List<double>();
            for (var i = 1; i <= frames; i++)
            {
                clock.Restart();
                engine.View = v with { X = v.X - i * 5, Y = v.Y - i * 3 };
                Frame();
                moves.Add(clock.Elapsed.TotalMilliseconds);
                gpu.Poll();
            }
            made["move " + name] = Stats(moves);
        }
        gpu.ReadAll();
        made["error"] = gl.GetError();
        made["memory MB"] = Environment.WorkingSet / 1024 / 1024;
        return made;
    }

    private static string Stats(List<double> times)
    {
        var sorted = times.Order().ToList();
        return $"median {sorted[sorted.Count / 2]:0.0}, 95 % {sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * 0.95))]:0.0}, most {sorted[^1]:0.0} (frame {times.IndexOf(sorted[^1]) + 1})";
    }

    private static uint Pixel(Gpu gpu, Document document, double x, double y)
    {
        var target = gpu.Target("pixel", 1, 1);
        gpu.Compose(target, document, document.Layers, new View(1, -Math.Floor(x), -Math.Floor(y)));
        return BitConverter.ToUInt32(gpu.Read(target, 1, 1));
    }

    /// <summary>The pictures of web/pixels.mjs, one file each: the finished picture, the painted layer, the screen while it is painted, and every blend mode.</summary>
    public static void Pixels(Gl gl, string folder)
    {
        Directory.CreateDirectory(folder);
        using var gpu = new Gpu(gl);
        var engine = new Engine(gpu);
        engine.Show(Document.Noise(1500, 1100, 5, "normal", "multiply", "overlay", "softLight", "colorBurn"));
        engine.View = new View(0.6, 0, 0);
        var screen = gpu.Target("screen", 900, 660);
        engine.Frame(screen.Frame, 900, 660);
        engine.Begin(new Brush(90, 0.6, 0.8, UsesPressure: true) { Colour = (1, 0.33f, 0.44f) }, Point(0));
        for (var i = 1; i <= 40; i++)
        {
            engine.Move([Point(i)]);
            if (i % 5 == 0) engine.Frame(screen.Frame, 900, 660);
        }
        File.WriteAllBytes(Path.Combine(folder, "painting.rgba"), gpu.Read(gpu.Target("view", 900, 660), 900, 660));
        engine.End();
        engine.Begin(new Brush(60, 1, 1, IsErasing: true), new PenPoint(200, 900));
        engine.Move([new PenPoint(700, 300), new PenPoint(1300, 800)]);
        var done = engine.End()!;
        File.WriteAllBytes(Path.Combine(folder, "layer.rgba"), [.. Tiles.All(1500, 1100).SelectMany(key => done.ActiveLayer.Tiles[key].Read())]);
        File.WriteAllBytes(Path.Combine(folder, "picture.rgba"), Flat(gpu, done));
        foreach (var mode in (string[])["normal", "multiply", "darken", "colorBurn", "lighten", "screen", "colorDodge", "add", "overlay", "softLight", "hardLight", "difference", "exclusion", "hue", "saturation", "color", "luminosity"])
            File.WriteAllBytes(Path.Combine(folder, $"mode-{mode}.rgba"), Flat(gpu, Document.Noise(300, 200, 2, "normal", mode)));
    }

    private static PenPoint Point(int i) => new(100 + i * 32, 550 + 300 * Math.Sin(i / 4.0), 0.2 + 0.8 * Math.Abs(Math.Sin(i / 7.0)));

    private static byte[] Flat(Gpu gpu, Document document) => [.. Tiles.All(document.Width, document.Height).SelectMany(key =>
    {
        var t = Tiles.Rect(key, document.Width, document.Height);
        var target = gpu.Target("export", Tiles.Size, Tiles.Size);
        gpu.Compose(target, document, document.Layers, new View(1, -t.X, -t.Y));
        return gpu.Read(target, (int)t.W, (int)t.H);
    })];
}
