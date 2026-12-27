using System.Text.Json;

namespace MatPixelDesktop.Core.Models;

// What the editor asks for, beside the picture or as a dialog: docs/HOST.md of MatPixel, "A form", parts "values" and "dialogs". The editor sends all of it; nothing is made up here.

/// <param name="Look">"main", "danger" or null.</param>
public sealed record FormButton(string Id, string Text, string? Look = null);

/// <param name="Id">Never comes back for another form.</param>
/// <param name="Kind">adjust, effects, fill, filter or dialog.</param>
public sealed record EditorForm(string Id, string Kind, string Title, string Icon, bool Wide, IReadOnlyList<ToolOption> Fields, IReadOnlyList<FormButton> Buttons);

/// <summary>What stands in a form.</summary>
/// <param name="Hidden">The keys of the fields that have no use now.</param>
/// <param name="Problem">Why it could not be done; empty when there is nothing to say.</param>
/// <param name="Busy">It is being done.</param>
public sealed record FormState(string Id, IReadOnlyDictionary<string, JsonElement> Values, IReadOnlyList<string> Hidden, string Problem, bool Busy);

/// <summary>How often every value of 0 to 255 is there in the picture, as heights of 0 to 100, by the names of the colours.</summary>
public sealed record FormCounts(string Id, IReadOnlyDictionary<string, IReadOnlyList<double>> Heights);

/// <summary>What the page asks now, the last one on top.</summary>
public sealed record FormStack(IReadOnlyList<EditorForm> Dialogs);

public sealed record FormAnswers(IReadOnlyList<FormState> Answers);

/// <summary>A part of the list of shortcuts.</summary>
public sealed record KeyGroup(string Text, IReadOnlyList<KeyRow> Rows);

public sealed record KeyRow(string Text, string Keys);

/// <summary>A point of a curve, both 0 to 255.</summary>
public readonly record struct CurvePoint(double X, double Y);

/// <summary>The curves of an adjustment: how a colour becomes another one. The page calculates the same (core/adjust.js of MatPixel).</summary>
public static class Curves
{
    public const int Least = 2, Most = 16;

    /// <returns>Null when that is no curve.</returns>
    public static IReadOnlyList<CurvePoint>? Read(JsonElement value, string channel)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(channel, out var list) || list.ValueKind != JsonValueKind.Array) return null;
        var points = new List<CurvePoint>();
        foreach (var point in list.EnumerateArray())
        {
            if (point.ValueKind != JsonValueKind.Array || point.GetArrayLength() != 2 || !point[0].TryGetDouble(out var x) || !point[1].TryGetDouble(out var y)) return null;
            points.Add(new CurvePoint(x, y));
        }
        return points.Count >= Least ? points : null;
    }

    public static double[][] Write(IEnumerable<CurvePoint> points) => [.. points.Select(point => new[] { point.X, point.Y })];

    /// <summary>The value for every one of 0 to 255: a smooth line through the points that never swings beyond them.</summary>
    public static double[] Table(IReadOnlyList<CurvePoint> points)
    {
        var last = points.Count - 1;
        var slopes = new double[last];
        for (var i = 0; i < last; i++) slopes[i] = (points[i + 1].Y - points[i].Y) / (points[i + 1].X - points[i].X);
        var tangents = new double[last + 1];
        (tangents[0], tangents[last]) = (slopes[0], slopes[last - 1]);
        for (var i = 1; i < last; i++) tangents[i] = slopes[i - 1] * slopes[i] <= 0 ? 0 : 2 / (1 / slopes[i - 1] + 1 / slopes[i]);
        var table = new double[256];
        for (int x = 0, at = 0; x < 256; x++)
        {
            if (x <= points[0].X) table[x] = points[0].Y;
            else if (x >= points[last].X) table[x] = points[last].Y;
            else
            {
                while (x > points[at + 1].X) at++;
                var (from, to) = (points[at], points[at + 1]);
                var width = to.X - from.X;
                var t = (x - from.X) / width;
                var s = 1 - t;
                table[x] = Math.Clamp(from.Y * (1 + 2 * t) * s * s + width * tangents[at] * t * s * s + to.Y * t * t * (3 - 2 * t) - width * tangents[at + 1] * t * t * s, 0, 255);
            }
        }
        return table;
    }
}
