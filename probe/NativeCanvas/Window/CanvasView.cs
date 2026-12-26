using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Rendering;

namespace NativeCanvas.Window;

/// <summary>The first native way: a control of Avalonia. It can have other controls above it, and its picture waits for the frames of Avalonia.</summary>
internal sealed class CanvasView : OpenGlControlBase, ICustomHitTest
{
    private readonly Easel _easel;

    public CanvasView(Easel easel)
    {
        _easel = easel;
        easel.Changed += RequestNextFrameRendering;
    }

    private double Scale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    protected override void OnOpenGlInit(GlInterface gl) => _easel.Start(gl.GetProcAddress);
    protected override void OnOpenGlDeinit(GlInterface gl) => _easel.Stop();

    protected override void OnOpenGlRender(GlInterface gl, int frame)
    {
        // As OpenGlControlBase counts them.
        _easel.Draw((uint)frame, Math.Max(1, (int)(Bounds.Width * Scale)), Math.Max(1, (int)(Bounds.Height * Scale)), Scale);
        if (_easel.IsReading) RequestNextFrameRendering();
    }

    /// <summary>What the graphics card draws is nothing Avalonia knows of: without this the pointer goes through it.</summary>
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    private Easel.Point At(PointerPoint p) => new(p.Position.X * Scale, p.Position.Y * Scale, p.Properties.Pressure, p.Properties.XTilt, p.Properties.YTilt);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        e.Pointer.Capture(this);
        e.Handled = true;
        if (point.Properties.IsMiddleButtonPressed || point.Properties.IsRightButtonPressed) _easel.Grab(point.Position.X * Scale, point.Position.Y * Scale);
        else _easel.Down(At(point), point.Pointer.Type, point.Properties.IsEraser);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _easel.Move([.. e.GetIntermediatePoints(this).Select(At)], e.Pointer.Type);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _easel.Up(At(e.GetCurrentPoint(this)));
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var p = e.GetPosition(this);
        _easel.ZoomAt(Math.Pow(1.25, e.Delta.Y), p.X * Scale, p.Y * Scale);
        e.Handled = true;
    }
}
