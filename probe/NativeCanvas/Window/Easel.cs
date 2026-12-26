using System.Diagnostics;
using Avalonia.Input;
using MatDesktop;
using NativeCanvas.Core;

namespace NativeCanvas.Window;

/// <summary>What the canvas does, whoever shows it: picture, view, brush, and the hand in pixels of the screen. The same for both native ways.</summary>
internal sealed class Easel
{
    private readonly Stopwatch _clock = new();
    /// <summary>What the hand did, in its order. Only a frame has the graphics card, and two strokes may come between two frames.</summary>
    private readonly List<Action> _work = [];
    private readonly Stack<Document> _back = new();
    private Gpu? _gpu;
    private Engine? _engine;
    private View? _view;
    /// <summary>The size the picture was fitted into; null when somebody chose the view.</summary>
    private (int W, int H)? _fitted;
    private (double X, double Y)? _hand;
    private bool _isDown;

    public Brush Brush { get; set; } = new(40, 0.8) { Colour = (1, 0.33f, 0.44f) };
    public Document Document { get; private set; } = Document.Paper(6000, 4000, 4);

    /// <summary>There is something new to show.</summary>
    public event Action? Changed;
    public event Action? Drawn;
    /// <summary>After every event of the pointer.</summary>
    public event Action? Heard;

    public double FrameMs { get; private set; }
    public string Card { get; private set; } = "";
    public PointerType Pointer { get; private set; }
    public double Pressure { get; private set; }
    public (double X, double Y) Tilt { get; private set; }
    /// <summary>How many points came with the last event: a pen sends more than the screen shows.</summary>
    public int PointsPerEvent { get; private set; }
    public double Zoom => _view?.Z ?? 1;
    public string? Problem { get; private set; }
    public bool IsReading => _gpu?.IsReading == true;

    public void Start(Func<string, nint> find)
    {
        try
        {
            var gl = new Gl(find);
            Card = gl.Card;
            _gpu = new Gpu(gl);
            _engine = new Engine(_gpu);
            _engine.Show(Document);
        }
        catch (Exception exception) { Problem = exception.Message; }
    }

    public void Stop()
    {
        _gpu?.Dispose();
        (_gpu, _engine) = (null, null);
    }

    /// <summary>Everything the hand did, and then the picture into the frame.</summary>
    public void Draw(uint frame, int w, int h, double scale)
    {
        if (_engine is null || _gpu is null) return;
        _clock.Restart();
        foreach (var work in _work) work();
        _work.Clear();
        if (_view is null || _fitted is { } size && size != (w, h))
        {
            _view = View.Fit(Document.Width, Document.Height, new Area(24, 24, Math.Max(1, w - 48), Math.Max(1, h - 48)));
            _fitted = (w, h);
        }
        _engine.View = _view.Value;
        _engine.Ratio = scale;
        var desk = MatTheme.ToColor(MatTheme.ColorOf("--mat-bg"));
        _engine.Desk = (desk.R / 255f, desk.G / 255f, desk.B / 255f);
        _engine.Frame(frame, w, h);
        _gpu.Poll();
        FrameMs = _clock.Elapsed.TotalMilliseconds;
        Drawn?.Invoke();
    }

    public void Show(Document document, View? view = null)
    {
        _back.Clear();
        (_view, _fitted) = (view, null);
        Use(document);
    }

    public void Undo()
    {
        if (_back.Count > 0) Use(_back.Pop());
    }

    private void Use(Document document)
    {
        Document = document;
        _work.Add(() => _engine!.Show(document));
        Changed?.Invoke();
    }

    public void Fit()
    {
        _view = null;
        Changed?.Invoke();
    }

    public void ZoomAt(double by, double x, double y)
    {
        if (_view is not { } view) return;
        (_view, _fitted) = (view.ZoomAt(view.Z * by, x, y), null);
        Changed?.Invoke();
    }

    // ---- the hand, in pixels of the screen ---------------------------------------------------------------------------------------

    public readonly record struct Point(double X, double Y, double Pressure = 0.5, double TiltX = 0, double TiltY = 0);

    private PenPoint At(Point p)
    {
        var (x, y) = _view!.Value.ToPicture(p.X, p.Y);
        return new PenPoint(x, y, p.Pressure);
    }

    public void Down(Point p, PointerType type, bool isEraser)
    {
        Note([p], type);
        if (_engine is null || _view is null) return;
        var (brush, start) = (Brush with { UsesPressure = type == PointerType.Pen, IsErasing = Brush.IsErasing || isEraser }, At(p));
        _isDown = true;
        _work.Add(() => _engine!.Begin(brush, start));
        Changed?.Invoke();
    }

    public void Grab(double x, double y) => _hand = (x, y);

    public void Move(IReadOnlyList<Point> points, PointerType type)
    {
        Note(points, type);
        var last = points[^1];
        if (_hand is { } from && _view is { } view)
        {
            _view = view with { X = Math.Round(view.X + last.X - from.X), Y = Math.Round(view.Y + last.Y - from.Y) };
            (_hand, _fitted) = ((last.X, last.Y), null);
        }
        else if (_isDown)
        {
            var path = points.Select(At).ToList();
            _work.Add(() => _engine!.Move(path));
        }
        else return;
        Changed?.Invoke();
    }

    public void Up(Point p)
    {
        _hand = null;
        if (!_isDown) return;
        _isDown = false;
        // A pen that leaves has no pressure any more: the line keeps the last one.
        var end = At(p) with { Pressure = Pressure };
        _work.Add(() =>
        {
            _engine!.Move([end]);
            if (_engine.End() is not { } next) return;
            _back.Push(Document);
            Document = next;
        });
        Changed?.Invoke();
    }

    private void Note(IReadOnlyList<Point> points, PointerType type)
    {
        var last = points[^1];
        (Pointer, Pressure, Tilt, PointsPerEvent) = (type, last.Pressure, (last.TiltX, last.TiltY), points.Count);
        Heard?.Invoke();
    }
}
