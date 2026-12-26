using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace NativeCanvas.Core;

/// <summary>Something to draw into.</summary>
public readonly record struct Target(uint Texture, uint Frame, int W, int H, string Name);

/// <summary>What is being drawn onto a layer: how much every pixel is covered is in one mask per tile.</summary>
public sealed class Paint
{
    public required string Layer { get; init; }
    public required (float R, float G, float B) Colour { get; init; }
    public bool IsErasing { get; init; }
    public double Opacity { get; init; } = 1;
    public double Hardness { get; init; } = 1;
    public Dictionary<int, Cover> Masks { get; } = [];
    public Area? Bounds { get; set; }

    public sealed class Cover(uint texture)
    {
        public uint Texture { get; } = texture;
        public bool IsDirty { get; set; } = true;
    }
}

/// <summary>The graphics card: gpu.js of the web editor in C#, with the same programs (shaders.json) and the same order of work. Without masks, groups, adjustments and effects.</summary>
public sealed unsafe class Gpu : IDisposable
{
    private const uint Texture2D = 0x0DE1, TextureArray = 0x8C1A, Frame = 0x8D40, ReadFrame = 0x8CA8, DrawFrame = 0x8CA9, Colour0 = 0x8CE0, Texture0 = 0x84C0, Rgba = 0x1908, Rgba8 = 0x8058, R8 = 0x8229, Red = 0x1903,
        Byte = 0x1401, Blend = 0x0BE2, ScissorTest = 0x0C11, FuncAdd = 0x8006, Max = 0x8008, One = 1, OneMinusSourceAlpha = 0x0303, ArrayBuffer = 0x8892, StreamDraw = 0x88E0, StreamRead = 0x88E1,
        PackBuffer = 0x88EB, Strip = 5, Triangles = 4, Float = 0x1406, ColourBit = 0x4000;

    private sealed class Entry
    {
        public required uint Texture;
        public required long Bytes;
        public bool HasMips;
        public int Used;
    }

    private sealed record Program(uint Id, Dictionary<string, int> At);
    private sealed record Reading(uint Buffer, int Size, nint Sync, Action<byte[]> Done);

    private readonly Gl _gl;
    private readonly Dictionary<string, Program> _programs = [];
    private readonly List<string> _modes;
    private readonly Dictionary<Snapshot, Entry> _cache = [];
    private readonly Dictionary<string, Target> _targets = [];
    private readonly List<Reading> _reads = [];
    private readonly uint _array, _pieces, _buffer, _tileFrame, _black, _white, _noSheet, _noIndex;
    private readonly long _budget;
    private long _bytes;
    private float[] _points = new float[600];

    public Gpu(Gl gl, long budget = 1024L * 1024 * 1024)
    {
        (_gl, _budget) = (gl, budget);
        using var file = JsonDocument.Parse(typeof(Gpu).Assembly.GetManifestResourceStream("shaders.json")!);
        _modes = [.. file.RootElement.GetProperty("modes").EnumerateArray().Select(m => m.GetString()!)];
        var units = file.RootElement.GetProperty("units").EnumerateObject().ToDictionary(u => u.Name, u => u.Value.GetInt32());
        foreach (var program in file.RootElement.GetProperty("programs").EnumerateObject())
        {
            var id = gl.Program(Ours(program.Value[0].GetString()!), Ours(program.Value[1].GetString()!));
            gl.UseProgram(id);
            var at = new Dictionary<string, int>();
            foreach (var name in (string[])["uTile", "uView", "uTarget", "uSource", "uOpacity", "uMode", "uStroke", "uPaint", "uMost", "uKeepMoves", "uCrisp", "uA", "uB", "uLine", "uAmount", "uValue", "uKeepRest", "uWarp", "uSize",
                "uHard", "uPicture", "uDesk", "uLight", "uDark", "uRatio", "uTime"]) at[name] = gl.Uniform(id, name);
            foreach (var (name, unit) in units) if (gl.Uniform(id, name) is >= 0 and var place) gl.Uniform1i(place, unit);
            _programs[program.Name] = new Program(id, at);
        }
        (_array, _pieces, _buffer, _tileFrame) = (gl.Array(), gl.Array(), gl.Buffer(), gl.Frame());
        gl.Disable(0x0BD0);
        gl.PixelStorei(0x0CF5, 1);
        gl.PixelStorei(0x0D05, 1);
        uint Flat(byte value)
        {
            var texture = Texture(1, 1, R8, 1);
            gl.TexSubImage2D(Texture2D, 0, 0, 0, 1, 1, Red, Byte, &value);
            return texture;
        }
        (_black, _white) = (Flat(0), Flat(255));
        // A sheet without anything in it: every sampler of a program needs a texture of its kind.
        uint Plain(uint kind)
        {
            var texture = gl.Texture();
            gl.ActiveTexture(Texture0);
            gl.BindTexture(kind, texture);
            foreach (var name in (uint[])[0x2801, 0x2800]) gl.TexParameteri(kind, name, 0x2600);
            foreach (var name in (uint[])[0x2802, 0x2803]) gl.TexParameteri(kind, name, 0x812F);
            return texture;
        }
        _noSheet = Plain(TextureArray);
        gl.TexImage3D(TextureArray, 0, (int)Rgba8, 1, 1, 1, 0, Rgba, Byte, null);
        _noIndex = Plain(Texture2D);
        short none = -1;
        gl.TexImage2D(Texture2D, 0, 0x8233, 1, 1, 0, 0x8D94, 0x1402, &none);
    }

    public Gl Gl => _gl;
    public int FrameNumber { get; set; }
    public bool IsReading => _reads.Count > 0;

    /// <summary>The programs are GLSL ES 3.00; OpenGL of a Mac wants another first line and nothing else.</summary>
    private string Ours(string text) => _gl.IsEs ? text : "#version 410 core\n" + text[(text.IndexOf(";precision highp isampler2D;", StringComparison.Ordinal) + ";precision highp isampler2D;".Length)..];

    // ---- textures ------------------------------------------------------------------------------------------------------------

    private uint Texture(int w, int h, uint inner, int levels)
    {
        var texture = _gl.Texture();
        _gl.ActiveTexture(Texture0);
        _gl.BindTexture(Texture2D, texture);
        if (_gl.HasStorage) _gl.TexStorage2D(Texture2D, levels, inner, w, h);
        else
        {
            for (var level = 0; level < levels; level++) _gl.TexImage2D(Texture2D, level, (int)inner, Math.Max(1, w >> level), Math.Max(1, h >> level), 0, inner == R8 ? Red : Rgba, Byte, null);
            _gl.TexParameteri(Texture2D, 0x813D, levels - 1);
        }
        _gl.TexParameteri(Texture2D, 0x2801, levels > 1 ? 0x2703 : 0x2601);
        _gl.TexParameteri(Texture2D, 0x2800, 0x2601);
        _gl.TexParameteri(Texture2D, 0x2802, 0x812F);
        _gl.TexParameteri(Texture2D, 0x2803, 0x812F);
        return texture;
    }

    private void Bind(uint unit, uint texture, uint kind = Texture2D)
    {
        _gl.ActiveTexture(Texture0 + unit);
        _gl.BindTexture(kind, texture);
    }

    /// <summary>A named picture to draw into; made again when its size changes.</summary>
    public Target Target(string name, int w, int h)
    {
        if (_targets.TryGetValue(name, out var old))
        {
            if (old.W == w && old.H == h) return old;
            _gl.DropTexture(old.Texture);
            _gl.DropFrame(old.Frame);
        }
        var (texture, frame) = (Texture(w, h, Rgba8, 1), _gl.Frame());
        _gl.BindFramebuffer(Frame, frame);
        _gl.FramebufferTexture2D(Frame, Colour0, Texture2D, texture, 0);
        return _targets[name] = new Target(texture, frame, w, h, name);
    }

    public bool HasTarget(string name, int w, int h) => _targets.TryGetValue(name, out var old) && old.W == w && old.H == h;

    private Target Beside(Target target, string name)
    {
        var isTile = target.Name.StartsWith("tile", StringComparison.Ordinal);
        return Target($"{target.Name}-{name}", isTile ? Tiles.Size : target.W, isTile ? Tiles.Size : target.H) with { W = target.W, H = target.H };
    }

    private Target Into(uint texture, int w, int h)
    {
        _gl.BindFramebuffer(Frame, _tileFrame);
        _gl.FramebufferTexture2D(Frame, Colour0, Texture2D, texture, 0);
        return new Target(texture, _tileFrame, w, h, "tile");
    }

    private static int Levels(int w, int h) => (int)Math.Floor(Math.Log2(Math.Max(w, h))) + 1;

    private uint TextureOf(Snapshot snapshot, bool mips)
    {
        if (!_cache.TryGetValue(snapshot, out var entry))
        {
            var isPlain = snapshot.Solid is not null;
            var (w, h) = isPlain ? (1, 1) : (snapshot.W, snapshot.H);
            var texture = Texture(w, h, Rgba8, isPlain ? 1 : Levels(w, h));
            var solid = snapshot.Solid ?? 0;
            if (isPlain) _gl.TexSubImage2D(Texture2D, 0, 0, 0, 1, 1, Rgba, Byte, &solid);
            else fixed (byte* bytes = snapshot.Raw) _gl.TexSubImage2D(Texture2D, 0, 0, 0, w, h, Rgba, Byte, bytes);
            entry = Keep(snapshot, texture, (long)Math.Ceiling(w * h * 4 * (isPlain ? 1 : 4 / 3.0)), isPlain);
        }
        entry.Used = FrameNumber;
        if (mips && !entry.HasMips)
        {
            Bind(0, entry.Texture);
            _gl.GenerateMipmap(Texture2D);
            entry.HasMips = true;
        }
        return entry.Texture;
    }

    private Entry Keep(Snapshot snapshot, uint texture, long bytes, bool hasMips)
    {
        _bytes += bytes;
        return _cache[snapshot] = new Entry { Texture = texture, Bytes = bytes, HasMips = hasMips, Used = FrameNumber };
    }

    private void Drop(Snapshot snapshot)
    {
        if (!_cache.Remove(snapshot, out var entry)) return;
        _gl.DropTexture(entry.Texture);
        _bytes -= entry.Bytes;
    }

    /// <summary>Back under the budget: what was not drawn for the longest time goes first; what this frame drew stays.</summary>
    public void Evict()
    {
        if (_bytes <= _budget) return;
        foreach (var (snapshot, _) in _cache.Where(e => e.Value.Used < FrameNumber && e.Key.Pending is null).OrderBy(e => e.Value.Used).ToList())
        {
            if (_bytes <= _budget * 0.9) break;
            Drop(snapshot);
        }
    }

    // ---- reading back -----------------------------------------------------------------------------------------------------------

    private Action ReadLater(int w, int h, Action<byte[]> done)
    {
        var (buffer, size) = (_gl.Buffer(), w * h * 4);
        _gl.BindBuffer(PackBuffer, buffer);
        _gl.BufferData(PackBuffer, size, null, StreamRead);
        _gl.ReadPixels(0, 0, w, h, Rgba, Byte, null);
        _gl.BindBuffer(PackBuffer, 0);
        var reading = new Reading(buffer, size, _gl.FenceSync(0x9117, 0), done);
        _reads.Add(reading);
        return () => Finish(reading);
    }

    private void Finish(Reading reading)
    {
        if (!_reads.Remove(reading)) return;
        var bytes = new byte[reading.Size];
        _gl.BindBuffer(PackBuffer, reading.Buffer);
        new ReadOnlySpan<byte>(_gl.MapBufferRange(PackBuffer, 0, reading.Size, 1), reading.Size).CopyTo(bytes);
        _gl.UnmapBuffer(PackBuffer);
        _gl.BindBuffer(PackBuffer, 0);
        _gl.DropBuffer(reading.Buffer);
        _gl.DeleteSync(reading.Sync);
        reading.Done(bytes);
    }

    /// <summary>Takes what has arrived, a few at a time.</summary>
    public void Poll(int most = 6)
    {
        foreach (var reading in _reads.Take(most).ToList())
        {
            if (_gl.ClientWaitSync(reading.Sync, 0, 0) == 0x911B) break;
            Finish(reading);
        }
        if (_reads.Count > 0) _gl.Flush();
    }

    public void ReadAll() { while (_reads.Count > 0) Finish(_reads[0]); }

    // ---- drawing -----------------------------------------------------------------------------------------------------------------

    /// <summary>Draws layers from the bottom up into a target, or into a part of it.</summary>
    public void Compose(Target target, Document document, IEnumerable<Layer> layers, View view, Area? region = null, bool clear = true, Paint? paint = null)
    {
        var full = new Area(0, 0, target.W, target.H);
        if ((region is { } part ? part.Outward().With(full) : full) is not { } r) return;
        if (clear)
        {
            Aim(target, r);
            _gl.ClearColor(0, 0, 0, 0);
            _gl.Clear(ColourBit);
        }
        var keys = Tiles.In(new Area((r.X - view.X) / view.Z, (r.Y - view.Y) / view.Z, r.W / view.Z, r.H / view.Z), document.Width, document.Height);
        foreach (var layer in layers)
            if (layer.IsVisible && layer.Opacity > 0) Quads(target, document, layer, view, r, keys, paint?.Layer == layer.Id ? paint : null);
        _gl.Disable(ScissorTest);
        _gl.Disable(Blend);
    }

    private void Aim(Target target, Area region)
    {
        _gl.BindFramebuffer(Frame, target.Frame);
        if (target.Frame == _tileFrame) _gl.FramebufferTexture2D(Frame, Colour0, Texture2D, target.Texture, 0);
        _gl.Viewport(0, 0, target.W, target.H);
        _gl.Enable(ScissorTest);
        _gl.Scissor((int)region.X, (int)region.Y, (int)region.W, (int)region.H);
    }

    private readonly List<(int Key, uint Texture, uint Cover)> _list = [];

    private void Quads(Target target, Document document, Layer layer, View view, Area region, List<int> keys, Paint? paint)
    {
        var mips = view.Z < 1;
        _list.Clear();
        foreach (var key in keys)
        {
            var cover = paint?.Masks.GetValueOrDefault(key);
            var isHere = layer.Tiles.TryGetValue(key, out var snapshot) && !snapshot.IsEmpty;
            if (!isHere && !(cover is not null && !paint!.IsErasing)) continue;
            var texture = isHere ? TextureOf(snapshot!, mips) : _nothing ??= Nothing();
            if (cover is { IsDirty: true } && mips)
            {
                Bind(1, cover.Texture);
                _gl.GenerateMipmap(Texture2D);
                cover.IsDirty = false;
            }
            _list.Add((key, texture, cover?.Texture ?? 0));
        }
        if (_list.Count == 0) return;
        var isMixing = layer.Blend != "normal";
        if (isMixing)
        {
            // What is below, to read from while drawing over it.
            var back = Beside(target, "back");
            Aim(target, region);
            Bind(2, back.Texture);
            _gl.CopyTexSubImage2D(Texture2D, 0, (int)region.X, (int)region.Y, (int)region.X, (int)region.Y, (int)region.W, (int)region.H);
            _gl.Disable(Blend);
        }
        else
        {
            Aim(target, region);
            _gl.Enable(Blend);
            _gl.BlendEquation(FuncAdd);
            _gl.BlendFunc(One, OneMinusSourceAlpha);
        }
        var (id, at) = _programs[(isMixing ? "blend" : "normal") + (paint is null ? "" : "+")];
        _gl.BindVertexArray(_array);
        _gl.UseProgram(id);
        _gl.Uniform3f(at["uView"], (float)view.Z, (float)view.X, (float)view.Y);
        _gl.Uniform2f(at["uTarget"], target.W, target.H);
        _gl.Uniform1f(at["uOpacity"], (float)layer.Opacity);
        _gl.Uniform1i(at["uSource"], 0);
        if (isMixing) _gl.Uniform1i(at["uMode"], _modes.IndexOf(layer.Blend));
        if (paint is not null) Dip(at, paint);
        foreach (var (key, texture, cover) in _list)
        {
            var t = Tiles.Rect(key, document.Width, document.Height);
            _gl.Uniform4f(at["uTile"], (float)t.X, (float)t.Y, (float)t.W, (float)t.H);
            if (paint is not null)
            {
                _gl.Uniform1i(at["uStroke"], cover == 0 ? 0 : paint.IsErasing ? 2 : 1);
                Bind(1, cover == 0 ? _black : cover);
                Bind(4, _white);
            }
            Bind(3, _white);
            Bind(0, texture);
            _gl.DrawArrays(Strip, 0, 4);
        }
        _gl.Disable(Blend);
    }

    private uint? _nothing;

    private uint Nothing()
    {
        uint zero = 0;
        var texture = Texture(1, 1, Rgba8, 1);
        _gl.TexSubImage2D(Texture2D, 0, 0, 0, 1, 1, Rgba, Byte, &zero);
        return texture;
    }

    /// <summary>The colour of a stroke for the program in use.</summary>
    private void Dip(Dictionary<string, int> at, Paint paint)
    {
        _gl.Uniform1i(at["uPaint"], 0);
        _gl.Uniform4f(at["uA"], paint.Colour.R, paint.Colour.G, paint.Colour.B, 1);
        _gl.Uniform1f(at["uAmount"], (float)paint.Opacity);
        _gl.Uniform1f(at["uValue"], 1);
        _gl.Uniform1i(at["uMost"], 6);
        _gl.Uniform1i(at["uCrisp"], 0);
        _gl.Uniform1i(at["uKeepMoves"], 0);
        _gl.Uniform1f(at["uKeepRest"], 1);
        _gl.Uniform2i(at["uSize"], 1, 1);
        Bind(5, _noSheet, TextureArray);
        Bind(6, _noIndex);
        Bind(7, _noSheet, TextureArray);
        Bind(8, _noIndex);
    }

    /// <summary>Copies a part of one target to the same place of another one of the same size.</summary>
    public void Copy(Target from, Target to, Area region)
    {
        if (region.Outward().With(new Area(0, 0, to.W, to.H)) is not { } r) return;
        _gl.BindFramebuffer(ReadFrame, from.Frame);
        _gl.BindFramebuffer(DrawFrame, to.Frame);
        var (x, y, x1, y1) = ((int)r.X, (int)r.Y, (int)(r.X + r.W), (int)(r.Y + r.H));
        _gl.BlitFramebuffer(x, y, x1, y1, x, y, x1, y1, ColourBit, 0x2600);
    }

    /// <summary>Lays a target over another one of the same size.</summary>
    public void Over(Target from, Target to, Area region)
    {
        if (region.Outward().With(new Area(0, 0, to.W, to.H)) is not { } r) return;
        var (id, at) = _programs["normal"];
        Aim(to, r);
        _gl.Enable(Blend);
        _gl.BlendEquation(FuncAdd);
        _gl.BlendFunc(One, OneMinusSourceAlpha);
        _gl.BindVertexArray(_array);
        _gl.UseProgram(id);
        _gl.Uniform3f(at["uView"], 1, 0, 0);
        _gl.Uniform2f(at["uTarget"], to.W, to.H);
        _gl.Uniform4f(at["uTile"], 0, 0, to.W, to.H);
        _gl.Uniform1f(at["uOpacity"], 1);
        _gl.Uniform1i(at["uSource"], 1);
        Bind(3, _white);
        Bind(0, from.Texture);
        _gl.DrawArrays(Strip, 0, 4);
        _gl.Disable(Blend);
        _gl.Disable(ScissorTest);
    }

    /// <summary>The desk, the picture and the chequers behind it, into the frame of the window.</summary>
    public void Present(Target target, uint frame, Document document, View view, (float, float, float) desk, double ratio)
    {
        var (id, at) = _programs["screen"];
        _gl.BindFramebuffer(Frame, frame);
        _gl.Viewport(0, 0, target.W, target.H);
        _gl.Disable(Blend);
        _gl.Disable(ScissorTest);
        _gl.BindVertexArray(_array);
        _gl.UseProgram(id);
        _gl.Uniform2f(at["uTarget"], target.W, target.H);
        _gl.Uniform2f(at["uPicture"], document.Width, document.Height);
        _gl.Uniform3f(at["uView"], (float)view.Z, (float)view.X, (float)view.Y);
        _gl.Uniform3f(at["uDesk"], desk.Item1, desk.Item2, desk.Item3);
        _gl.Uniform3f(at["uLight"], 1, 1, 1);
        _gl.Uniform3f(at["uDark"], 0.87f, 0.87f, 0.87f);
        _gl.Uniform1f(at["uRatio"], (float)ratio);
        _gl.Uniform1f(at["uTime"], -1);
        Bind(10, _black);
        Bind(0, target.Texture);
        _gl.DrawArrays(Triangles, 0, 3);
    }

    // ---- strokes ------------------------------------------------------------------------------------------------------------------

    /// <summary>Draws pieces into the masks and says which part of the picture they touch.</summary>
    public Area? DrawPieces(Paint paint, Document document, List<Piece> pieces)
    {
        var perTile = new Dictionary<int, List<Piece>>();
        Area? touched = null;
        foreach (var piece in pieces)
        {
            if (piece.Bounds.With(new Area(0, 0, document.Width, document.Height)) is not { } b) continue;
            touched = Area.Union(touched, b);
            foreach (var key in Tiles.In(b, document.Width, document.Height))
            {
                if (!perTile.TryGetValue(key, out var list)) perTile[key] = list = [];
                list.Add(piece);
            }
        }
        if (touched is null) return null;
        paint.Bounds = Area.Union(paint.Bounds, touched);
        var (id, at) = _programs["piece"];
        _gl.BindVertexArray(_pieces);
        _gl.BindBuffer(ArrayBuffer, _buffer);
        var count = perTile.Values.Sum(list => list.Count) * 6;
        if (_points.Length < count) _points = new float[count * 2];
        var n = 0;
        foreach (var list in perTile.Values)
            foreach (var (a, b) in list)
                foreach (var value in (ReadOnlySpan<double>)[a.X, a.Y, a.R, b.X, b.Y, b.R]) _points[n++] = (float)value;
        fixed (float* points = _points) _gl.BufferData(ArrayBuffer, count * 4, points, StreamDraw);
        for (uint i = 0; i < 2; i++)
        {
            _gl.EnableVertexAttribArray(i);
            _gl.VertexAttribDivisor(i, 1);
        }
        _gl.UseProgram(id);
        _gl.Uniform1f(at["uHard"], (float)paint.Hardness);
        nint offset = 0;
        foreach (var (key, list) in perTile)
        {
            var t = Tiles.Rect(key, document.Width, document.Height);
            var (w, h) = ((int)t.W, (int)t.H);
            if (!paint.Masks.TryGetValue(key, out var mask))
            {
                mask = paint.Masks[key] = new Paint.Cover(Texture(w, h, R8, Levels(w, h)));
                Into(mask.Texture, w, h);
                _gl.Disable(ScissorTest);
                _gl.ClearColor(0, 0, 0, 0);
                _gl.Clear(ColourBit);
            }
            else Into(mask.Texture, w, h);
            _gl.Viewport(0, 0, w, h);
            _gl.Enable(Blend);
            _gl.BlendEquation(Max);
            _gl.BlendFunc(One, One);
            _gl.Uniform4f(at["uTile"], (float)t.X, (float)t.Y, w, h);
            _gl.VertexAttribPointer(0, 3, Float, 0, 24, offset);
            _gl.VertexAttribPointer(1, 3, Float, 0, 24, offset + 12);
            _gl.DrawArraysInstanced(Strip, 0, 4, list.Count);
            offset += list.Count * 24;
            mask.IsDirty = true;
        }
        _gl.BlendEquation(FuncAdd);
        _gl.Disable(Blend);
        _gl.BindVertexArray(_array);
        return touched;
    }

    /// <summary>The stroke becomes part of the layer: new snapshots, whose pixels are read later.</summary>
    public Dictionary<int, Snapshot> Bake(Paint paint, Document document)
    {
        var layer = document.Layers.First(l => l.Id == paint.Layer);
        var plain = layer with { IsVisible = true, Opacity = 1, Blend = "normal" };
        var made = new Dictionary<int, Snapshot>();
        foreach (var key in paint.Masks.Keys.Where(key => !paint.IsErasing || layer.Tiles.ContainsKey(key)))
        {
            var t = Tiles.Rect(key, document.Width, document.Height);
            var (w, h) = ((int)t.W, (int)t.H);
            var texture = Texture(w, h, Rgba8, Levels(w, h));
            Compose(Into(texture, w, h), document, [plain], new View(1, -t.X, -t.Y), paint: paint);
            var snapshot = new Snapshot(w, h);
            Into(texture, w, h);
            snapshot.Pending = ReadLater(w, h, bytes => snapshot.Settle(bytes));
            Keep(snapshot, texture, (long)Math.Ceiling(w * h * 4 * 4 / 3.0), false);
            made[key] = snapshot;
        }
        _gl.Disable(ScissorTest);
        _gl.Flush();
        return made;
    }

    public void End(Paint paint)
    {
        foreach (var mask in paint.Masks.Values) _gl.DropTexture(mask.Texture);
        paint.Masks.Clear();
    }

    /// <summary>The pixels of a target, the top row first.</summary>
    public byte[] Read(Target target, int w, int h)
    {
        var bytes = new byte[w * h * 4];
        _gl.BindFramebuffer(Frame, target.Frame);
        fixed (byte* at = bytes) _gl.ReadPixels(0, 0, w, h, Rgba, Byte, at);
        return bytes;
    }

    /// <summary>Waits until the graphics card has finished: one pixel of the frame of the window comes back.</summary>
    public void Sync(uint frame)
    {
        uint pixel;
        _gl.BindFramebuffer(Frame, frame);
        _gl.ReadPixels(0, 0, 1, 1, Rgba, Byte, &pixel);
    }

    public void Dispose()
    {
        foreach (var entry in _cache.Values) _gl.DropTexture(entry.Texture);
        foreach (var target in _targets.Values)
        {
            _gl.DropTexture(target.Texture);
            _gl.DropFrame(target.Frame);
        }
        _cache.Clear();
        _targets.Clear();
    }
}
