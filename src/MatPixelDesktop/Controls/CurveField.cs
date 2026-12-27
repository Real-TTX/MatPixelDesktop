using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using MatDesktop;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>A curve from dark to light: a click adds a point, pulling moves it, pulled far out of the field or with the right button it goes. With the keys: Tab to the next point, the arrows move it, Delete takes it away.</summary>
internal sealed class CurveField : Control
{
    /// <summary>Around the field, for the points at its edges.</summary>
    private const double Room = 8;
    /// <summary>So near is a point meant, and so far outside it goes.</summary>
    private const double Near = 14, Far = 24;

    public static readonly StyledProperty<IBrush?> LineProperty = AvaloniaProperty.Register<CurveField, IBrush?>(nameof(Line));
    public static readonly StyledProperty<IBrush?> GridProperty = AvaloniaProperty.Register<CurveField, IBrush?>(nameof(Grid));
    public static readonly StyledProperty<IBrush?> CountsProperty = AvaloniaProperty.Register<CurveField, IBrush?>(nameof(Counts));
    public static readonly StyledProperty<IBrush?> ChosenProperty = AvaloniaProperty.Register<CurveField, IBrush?>(nameof(Chosen));

    private IReadOnlyList<CurvePoint> _points = [new(0, 0), new(255, 255)];
    private IReadOnlyList<double> _heights = [];
    private int _held = -1, _chosen = -1;
    private bool _isLeaving;

    static CurveField()
    {
        AffectsRender<CurveField>(LineProperty, GridProperty, CountsProperty, ChosenProperty, IsFocusedProperty);
        FocusableProperty.OverrideDefaultValue<CurveField>(true);
    }

    public CurveField()
    {
        Cursor = new Cursor(StandardCursorType.Cross);
        this.Use(LineProperty, "Mat.Text").Use(GridProperty, "Mat.Border").Use(CountsProperty, "Mat.TextFaint").Use(ChosenProperty, "Mat.Accent");
    }

    public IBrush? Line { get => GetValue(LineProperty); set => SetValue(LineProperty, value); }
    public IBrush? Grid { get => GetValue(GridProperty); set => SetValue(GridProperty, value); }
    public IBrush? Counts { get => GetValue(CountsProperty); set => SetValue(CountsProperty, value); }
    public IBrush? Chosen { get => GetValue(ChosenProperty); set => SetValue(ChosenProperty, value); }

    public bool IsHeld => _held >= 0;

    /// <summary>The curve has changed; true while somebody still pulls.</summary>
    public event Action<IReadOnlyList<CurvePoint>, bool>? Changed;

    /// <summary>The hand has gone without letting go.</summary>
    public event Action? Dropped;

    /// <param name="isOther">Another colour: no point of it is chosen.</param>
    public void Show(IReadOnlyList<CurvePoint> points, bool isOther = false)
    {
        if (IsHeld) return;
        _points = points;
        if (isOther || _chosen >= points.Count) _chosen = -1;
        InvalidateVisual();
    }

    public void Show(IReadOnlyList<double> heights)
    {
        _heights = heights;
        InvalidateVisual();
    }

    // ---------------------------------------------------------------------------------------- the hand

    private double Side => Math.Max(1, Math.Min(Bounds.Width, Bounds.Height) - 2 * Room);

    private Point PlaceOf(CurvePoint point) => new(Room + point.X / 255 * Side, Room + (1 - point.Y / 255) * Side);

    private CurvePoint At(Point at) => new((at.X - Room) / Side * 255, (1 - (at.Y - Room) / Side) * 255);

    private int NearestTo(Point at)
    {
        var (best, far) = (-1, Near);
        for (var i = 0; i < _points.Count; i++)
        {
            var way = PlaceOf(_points[i]) - at;
            var length = Math.Sqrt(way.X * way.X + way.Y * way.Y);
            if (length < far) (best, far) = (i, length);
        }
        return best;
    }

    /// <summary>Between its neighbours and inside the field.</summary>
    private static IReadOnlyList<CurvePoint> Moved(IReadOnlyList<CurvePoint> points, int index, CurvePoint to)
    {
        var (least, most) = (index > 0 ? points[index - 1].X + 1 : 0, index < points.Count - 1 ? points[index + 1].X - 1 : 255);
        return [.. points.Select((point, i) => i == index ? new CurvePoint(Math.Clamp(Math.Round(to.X), least, Math.Max(least, most)), Math.Clamp(Math.Round(to.Y), 0, 255)) : point)];
    }

    private static IReadOnlyList<CurvePoint> Without(IReadOnlyList<CurvePoint> points, int index) => [.. points.Where((_, i) => i != index)];

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var (at, buttons) = (e.GetPosition(this), e.GetCurrentPoint(this).Properties);
        Focus();
        e.Handled = true;
        var index = NearestTo(at);
        if (buttons.IsRightButtonPressed)
        {
            if (index >= 0) Remove(index);
            return;
        }
        if (!buttons.IsLeftButtonPressed) return;
        if (index < 0)
        {
            if (_points.Count >= Curves.Most) return;
            var added = At(at);
            index = _points.Count(point => point.X <= added.X);
            // Two points never stand one above the other.
            if ((index > 0 && added.X - _points[index - 1].X < 1) || (index < _points.Count && _points[index].X - added.X < 1)) return;
            _points = Moved([.. _points.Take(index), added, .. _points.Skip(index)], index, added);
        }
        (_held, _chosen, _isLeaving) = (index, index, false);
        e.Pointer.Capture(this);
        Changed?.Invoke(_points, true);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!IsHeld) return;
        var at = e.GetPosition(this);
        _points = Moved(_points, _held, At(at));
        _isLeaving = _points.Count > Curves.Least && !new Rect(Bounds.Size).Inflate(Far).Contains(at);
        Changed?.Invoke(Kept, true);
        InvalidateVisual();
    }

    private IReadOnlyList<CurvePoint> Kept => _isLeaving ? Without(_points, _held) : _points;

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!IsHeld || e.InitialPressMouseButton != MouseButton.Left) return;
        _points = Kept;
        if (_isLeaving) _chosen = -1;
        (_held, _isLeaving) = (-1, false);
        Changed?.Invoke(_points, false);
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!IsHeld) return;
        (_held, _isLeaving) = (-1, false);
        Dropped?.Invoke();
    }

    private void Remove(int index)
    {
        if (_points.Count <= Curves.Least) return;
        (_points, _chosen) = (Without(_points, index), -1);
        Changed?.Invoke(_points, false);
        InvalidateVisual();
    }

    // ---------------------------------------------------------------------------------------- the keys

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || IsHeld || (e.KeyModifiers & ~KeyModifiers.Shift) != 0) return;
        var by = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        var step = e.Key switch { Key.Left => new Vector(-by, 0), Key.Right => new Vector(by, 0), Key.Up => new Vector(0, by), Key.Down => new Vector(0, -by), _ => default };
        if (e.Key == Key.Tab && by == 1 && _chosen < _points.Count - 1) _chosen++;
        else if (e.Key == Key.Tab && by > 1 && _chosen > 0) _chosen--;
        else if (step != default && _chosen >= 0)
        {
            _points = Moved(_points, _chosen, new CurvePoint(_points[_chosen].X + step.X, _points[_chosen].Y + step.Y));
            Changed?.Invoke(_points, false);
        }
        else if (e.Key is Key.Delete or Key.Back && _chosen >= 0) Remove(_chosen);
        else return;
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        _chosen = IsHeld ? _chosen : -1;
        InvalidateVisual();
    }

    // ---------------------------------------------------------------------------------------- the picture

    protected override Size MeasureOverride(Size available)
    {
        var side = double.IsInfinity(available.Width) ? 256 : available.Width;
        return new Size(side, side);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var field = new Rect(Room, Room, Side, Side);
        using (context.PushOpacity(0.35)) Histogram.Draw(context, _heights, field, Counts);
        var thin = new Pen(Grid);
        for (var i = 0; i <= 4; i++)
        {
            var at = Room + Side * i / 4;
            context.DrawLine(thin, new Point(at, field.Top), new Point(at, field.Bottom));
            context.DrawLine(thin, new Point(field.Left, at), new Point(field.Right, at));
        }
        context.DrawLine(thin, field.BottomLeft, field.TopRight);

        var table = Curves.Table(Kept);
        var line = new StreamGeometry();
        using (var pen = line.Open())
        {
            pen.BeginFigure(PlaceOf(new CurvePoint(0, table[0])), isFilled: false);
            for (var x = 1; x < table.Length; x++) pen.LineTo(PlaceOf(new CurvePoint(x, table[x])));
            pen.EndFigure(isClosed: false);
        }
        context.DrawGeometry(null, new Pen(Line, 2), line);
        for (var i = 0; i < _points.Count; i++)
        {
            if (i == _held && _isLeaving) continue;
            context.DrawEllipse(i == _chosen ? Chosen : Brushes.White, new Pen(new SolidColorBrush(Colors.Black, 0.65), 1.5), PlaceOf(_points[i]), 5, 5);
        }
    }
}
