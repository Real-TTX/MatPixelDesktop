namespace NativeCanvas.Core;

public sealed record Brush(double Size, double Hardness = 1, double Opacity = 1, bool UsesPressure = false, bool IsErasing = false)
{
    public (float R, float G, float B) Colour { get; init; }
}

/// <summary>Shows a document and draws into it (engine.js). While somebody paints only the active layer is mixed again, between one picture of what is below it and one of what is above.</summary>
public sealed class Engine(Gpu gpu)
{
    private readonly List<Piece> _queue = [];
    private Stroke? _path;
    private Paint? _paint;
    private bool _isAllDirty = true;
    private Area? _dirty;
    private View? _shown;
    private (View View, Layer[] Layers)? _below, _above;

    public Gpu Gpu { get; } = gpu;
    public Document? Document { get; private set; }
    public View View { get; set; } = new(1, 0, 0);
    public (float, float, float) Desk { get; set; } = (0.1f, 0.1f, 0.1f);
    public double Ratio { get; set; } = 1;
    public bool IsPainting => _path is not null;

    public void Show(Document document, Area? changed = null)
    {
        var isSame = Document?.Width == document.Width && Document?.Height == document.Height;
        Document = document;
        if (changed is { } area && isSame && !_isAllDirty) _dirty = Area.Union(_dirty, area);
        else _isAllDirty = true;
    }

    /// <summary>One frame into the frame of the window (0 on a context without one is not possible: give a target).</summary>
    public void Frame(uint frame, int w, int h)
    {
        if (Document is not { } document || w < 1 || h < 1) return;
        Gpu.FrameNumber++;
        if (_paint is not null && _queue.Count > 0) _dirty = Area.Union(_dirty, DrawQueue());
        var before = Gpu.HasTarget("view", w, h);
        var target = Gpu.Target("view", w, h);
        if (!before || _shown != View)
        {
            Gpu.Compose(target, document, document.Layers, View, paint: _paint);
            _shown = View;
        }
        else if (_isAllDirty || _dirty is not null) Update(target, document, w, h);
        (_isAllDirty, _dirty) = (false, null);
        Gpu.Present(target, frame, document, View, Desk, Ratio);
        Gpu.Evict();
    }

    private void Update(Target target, Document document, int w, int h)
    {
        var region = _isAllDirty || _dirty is not { } d ? new Area(0, 0, w, h) : new Area(d.X * View.Z + View.X, d.Y * View.Z + View.Y, d.W * View.Z, d.H * View.Z).Inflate(4);
        var layers = document.Layers.Where(l => l.IsVisible).ToArray();
        var at = Array.FindIndex(layers, l => l.Id == document.Active);
        if (at < 0) { Gpu.Compose(target, document, layers, View, region, paint: _paint); return; }
        var (lower, upper) = (layers[..at], layers[(at + 1)..]);
        if (lower.Length > 0) Gpu.Copy(Kept("below", ref _below, document, lower, w, h), target, region);
        Gpu.Compose(target, document, [layers[at]], View, region, lower.Length == 0, _paint);
        if (upper.Length == 0) return;
        if (upper.Any(l => l.Blend != "normal")) Gpu.Compose(target, document, upper, View, region, clear: false);
        else Gpu.Over(Kept("above", ref _above, document, upper, w, h), target, region);
    }

    private Target Kept(string name, ref (View View, Layer[] Layers)? kept, Document document, Layer[] layers, int w, int h)
    {
        var isThere = Gpu.HasTarget(name, w, h);
        var target = Gpu.Target(name, w, h);
        if (isThere && kept is { } old && old.View == View && old.Layers.AsSpan().SequenceEqual(layers)) return target;
        Gpu.Compose(target, document, layers, View);
        kept = (View, layers);
        return target;
    }

    // ---- strokes ------------------------------------------------------------------------------------------------------------------

    public void Begin(Brush brush, PenPoint point)
    {
        Cancel();
        _paint = new Paint { Layer = Document!.Active, Colour = brush.Colour, IsErasing = brush.IsErasing, Opacity = brush.Opacity, Hardness = brush.Hardness };
        _path = new Stroke(brush.Size, brush.UsesPressure);
        Move([point]);
    }

    public void Move(IEnumerable<PenPoint> points)
    {
        if (_path is not null) _queue.AddRange(_path.Add(points));
    }

    private Area? DrawQueue()
    {
        var touched = Gpu.DrawPieces(_paint!, Document!, _queue);
        _queue.Clear();
        return touched;
    }

    /// <summary>The stroke is finished: the document with it, or null when it touched nothing. Needs the graphics card.</summary>
    public Document? End()
    {
        if (_paint is not { } paint || _path is null) return null;
        _queue.AddRange(_path.End());
        if (_queue.Count > 0) DrawQueue();
        (_paint, _path) = (null, null);
        var made = Gpu.Bake(paint, Document!);
        Gpu.End(paint);
        if (made.Count == 0) return null;
        var next = Document!.WithTiles(paint.Layer, made);
        Show(next, paint.Bounds);
        return next;
    }

    public void Cancel()
    {
        if (_paint is null) return;
        Gpu.End(_paint);
        (_paint, _path) = (null, null);
        _queue.Clear();
        _isAllDirty = true;
    }
}
