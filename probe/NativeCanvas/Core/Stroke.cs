namespace NativeCanvas.Core;

public readonly record struct PenPoint(double X, double Y, double Pressure = 1);

public readonly record struct Dot(double X, double Y, double R);

/// <summary>A short part of a stroke with a round end on both sides.</summary>
public readonly record struct Piece(Dot A, Dot B)
{
    public Area Bounds
    {
        get
        {
            var r = Math.Max(A.R, B.R) + 1.5;
            var (x, y) = (Math.Min(A.X, B.X) - r, Math.Min(A.Y, B.Y) - r);
            return new Area(x, y, Math.Max(A.X, B.X) + r - x, Math.Max(A.Y, B.Y) + r - y);
        }
    }
}

/// <summary>The points of a pointer become pieces: the same steps as stroke.js, so the same points give the same line.</summary>
public sealed class Stroke(double size, bool pressure)
{
    private const int Pieces = 24;
    private readonly double _radius = Math.Max(0.5, size / 2);
    private Dot? _last;
    private Dot _at;

    private Dot At(PenPoint p) => new(p.X, p.Y, pressure ? Math.Max(0.5, _radius * Math.Max(0.02, Math.Min(1, p.Pressure))) : _radius);

    public List<Piece> Add(IEnumerable<PenPoint> points)
    {
        var made = new List<Piece>();
        foreach (var raw in points)
        {
            var p = At(raw);
            if (_last is not { } last)
            {
                _last = _at = p;
                made.Add(new Piece(p, p));
                continue;
            }
            if (Length(p.X - last.X, p.Y - last.Y) < 0.25 && Math.Abs(p.R - last.R) < 0.25) continue;
            // The hand turned back: the line goes out to the point where it turned.
            if ((last.X - _at.X) * (p.X - last.X) + (last.Y - _at.Y) * (p.Y - last.Y) < 0)
            {
                made.Add(new Piece(_at, last));
                _at = last;
            }
            Curve(last, new Dot((p.X + last.X) / 2, (p.Y + last.Y) / 2, (p.R + last.R) / 2), made);
            _last = p;
        }
        return made;
    }

    /// <summary>The rest up to the last point.</summary>
    public List<Piece> End()
    {
        if (_last is not { } last || (_at.X == last.X && _at.Y == last.Y)) return [];
        var made = new List<Piece> { new(_at, last) };
        _at = last;
        return made;
    }

    private void Curve(Dot control, Dot to, List<Piece> made)
    {
        var from = _at;
        var n = Math.Max(1, Math.Min(Pieces, (int)Math.Ceiling(Math.Sqrt(Bend(from, control, to) / 0.5))));
        var a = from;
        for (var i = 1; i <= n; i++)
        {
            double t = (double)i / n, u = 1 - t;
            double Mix(double f, double c, double e) => u * u * f + 2 * u * t * c + t * t * e;
            var b = i == n ? to : new Dot(Mix(from.X, control.X, to.X), Mix(from.Y, control.Y, to.Y), Mix(from.R, control.R, to.R));
            made.Add(new Piece(a, b));
            a = b;
        }
        _at = to;
    }

    private static double Bend(Dot from, Dot control, Dot to)
    {
        double ax = control.X - from.X, ay = control.Y - from.Y, bx = to.X - control.X, by = to.Y - control.Y;
        var chord = Length(to.X - from.X, to.Y - from.Y);
        return chord < 0.01 ? 0 : Math.Abs(ax * by - ay * bx) / chord;
    }

    private static double Length(double x, double y) => Math.Sqrt(x * x + y * y);
}
