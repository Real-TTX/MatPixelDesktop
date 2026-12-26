using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Input;

namespace MatPixelDesktop.Controls;

/// <summary>Something one holds with the pointer and moves: a slider, the wheel of the colours. While somebody holds it nobody else moves it.</summary>
internal abstract class Held : RangeBase
{
    /// <summary>Somebody moves it; false at the end, which comes once for every hold.</summary>
    public event Action<bool>? Moved;

    public bool IsHeld { get; private set; }

    /// <returns>False when nothing has changed.</returns>
    protected abstract bool MoveTo(Point at);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Pointer.Capture(this);
        e.Handled = IsHeld = true;
        Follow(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (IsHeld) Follow(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!IsHeld || e.InitialPressMouseButton != MouseButton.Left) return;
        Follow(e);
        LetGo();
    }

    // Also when a dialog comes in between or the window goes away.
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        LetGo();
    }

    private void LetGo()
    {
        if (!IsHeld) return;
        IsHeld = false;
        Moved?.Invoke(false);
    }

    private void Follow(PointerEventArgs e)
    {
        if (MoveTo(e.GetPosition(this))) Moved?.Invoke(true);
    }
}
