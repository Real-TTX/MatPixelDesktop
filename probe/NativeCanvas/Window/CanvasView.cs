using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Rendering;
using MatDesktop;
using NativeCanvas.Core;

namespace NativeCanvas.Window;

/// <summary>The canvas as a control of Avalonia: the pointer goes in, the engine draws, nothing of a browser is between them.</summary>
internal sealed class CanvasView : OpenGlControlBase, ICustomHitTest
{
    private readonly Stopwatch _clock = new();
    /// <summary>What the hand did, in its order. Only a frame has the graphics card, and two strokes may come between two frames.</summary>
    private readonly List<Action> _work = [];
    private readonly Stack<Document> _back = new();
    private Gpu? _gpu;
    private Engine? _engine;
    private Document _document = Document.Paper(6000, 4000, 4);
    private View? _view;
    private Point? _hand;
    private bool _isDown;

    public Brush Brush { get; set; } = new(40, 0.8) { Colour = (1, 0.33f, 0.44f) };

    /// <summary>After every frame: what it cost, and the last point of the pointer.</summary>
    public event Action? Drawn;

    /// <summary>After every event of the pointer.</summary>
    public event Action? Heard;

    public double FrameMs { get; private set; }
    public string Card { get; private set; } = "";
    public PointerType Pointer { get; private set; }
    public float Pressure { get; private set; }
    public (float X, float Y) Tilt { get; private set; }

    /// <summary>How many points came with the last event: a pen sends more than the screen shows.</summary>
    public int PointsPerEvent { get; private set; }

    public double Zoom => _view?.Z ?? 1;
    public Document Document => _document;
    public string? Problem { get; private set; }

    /// <summary>For the measurement: the whole picture is replaced and looked at this way.</summary>
    public void Show(Document document, View? view = null)
    {
        _document = document;
        _back.Clear();
        _view = view;
        _work.Add(() => _engine!.Show(document));
        RequestNextFrameRendering();
    }

    public void Undo()
    {
        if (_back.Count == 0) return;
        _document = _back.Pop();
        _work.Add(() => _engine!.Show(_document));
        RequestNextFrameRendering();
    }

    public void ZoomBy(double by) => ZoomAt(by, Pixels.Width / 2.0, Pixels.Height / 2.0);

    public void Fit()
    {
        _view = null;
        RequestNextFrameRendering();
    }

    private double Scale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    // As OpenGlControlBase counts them.
    private PixelSize Pixels => new(Math.Max(1, (int)(Bounds.Width * Scale)), Math.Max(1, (int)(Bounds.Height * Scale)));

    protected override void OnOpenGlInit(GlInterface gl)
    {
        try
        {
            var own = new Gl(gl.GetProcAddress);
            Card = own.Card;
            _gpu = new Gpu(own);
            _engine = new Engine(_gpu);
            _engine.Show(_document);
        }
        catch (Exception exception) { Problem = exception.Message; }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _gpu?.Dispose();
        (_gpu, _engine) = (null, null);
    }

    protected override void OnOpenGlRender(GlInterface gl, int frame)
    {
        if (_engine is null || _gpu is null) return;
        _clock.Restart();
        foreach (var work in _work) work();
        _work.Clear();
        var size = Pixels;
        _view ??= View.Fit(_document.Width, _document.Height, new Area(24, 24, size.Width - 48, size.Height - 48));
        _engine.View = _view.Value;
        _engine.Ratio = Scale;
        var desk = MatTheme.ToColor(MatTheme.ColorOf("--mat-bg"));
        _engine.Desk = (desk.R / 255f, desk.G / 255f, desk.B / 255f);
        _engine.Frame((uint)frame, size.Width, size.Height);
        _gpu.Poll();
        FrameMs = _clock.Elapsed.TotalMilliseconds;
        Drawn?.Invoke();
        if (_gpu.IsReading) RequestNextFrameRendering();
    }

    /// <summary>What the graphics card draws is nothing Avalonia knows of: without this the pointer goes through it.</summary>
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    // ---- the pointer ------------------------------------------------------------------------------------------------------------

    private PenPoint At(PointerPoint p)
    {
        var (x, y) = _view!.Value.ToPicture(p.Position.X * Scale, p.Position.Y * Scale);
        return new PenPoint(x, y, p.Properties.Pressure);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_engine is null || _view is null) return;
        var point = e.GetCurrentPoint(this);
        Note(point, 1);
        e.Pointer.Capture(this);
        e.Handled = true;
        if (point.Properties.IsMiddleButtonPressed || point.Properties.IsRightButtonPressed)
        {
            _hand = point.Position;
            return;
        }
        var isPen = point.Pointer.Type == PointerType.Pen;
        var (brush, start) = (Brush with { UsesPressure = isPen, IsErasing = Brush.IsErasing || point.Properties.IsEraser }, At(point));
        _isDown = true;
        _work.Add(() => _engine!.Begin(brush, start));
        RequestNextFrameRendering();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_engine is null || _view is not { } view) return;
        var point = e.GetCurrentPoint(this);
        if (_hand is { } from)
        {
            var by = (point.Position - from) * Scale;
            _view = view with { X = Math.Round(view.X + by.X), Y = Math.Round(view.Y + by.Y) };
            _hand = point.Position;
            RequestNextFrameRendering();
            return;
        }
        if (!_isDown)
        {
            Note(point, 1);
            return;
        }
        var points = e.GetIntermediatePoints(this);
        Note(point, points.Count);
        var path = points.Select(At).ToList();
        _work.Add(() => _engine!.Move(path));
        RequestNextFrameRendering();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _hand = null;
        if (!_isDown) return;
        _isDown = false;
        // A pen that leaves has no pressure any more: the line keeps the last one.
        var end = At(e.GetCurrentPoint(this)) with { Pressure = Pressure };
        _work.Add(() =>
        {
            _engine!.Move([end]);
            if (_engine.End() is not { } next) return;
            _back.Push(_document);
            _document = next;
        });
        RequestNextFrameRendering();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var p = e.GetPosition(this);
        ZoomAt(Math.Pow(1.25, e.Delta.Y), p.X * Scale, p.Y * Scale);
        e.Handled = true;
    }

    private void ZoomAt(double by, double x, double y)
    {
        if (_view is not { } view) return;
        _view = view.ZoomAt(view.Z * by, x, y);
        RequestNextFrameRendering();
    }

    private void Note(PointerPoint point, int count)
    {
        Pointer = point.Pointer.Type;
        Pressure = point.Properties.Pressure;
        Tilt = (point.Properties.XTilt, point.Properties.YTilt);
        PointsPerEvent = count;
        Heard?.Invoke();
    }
}
