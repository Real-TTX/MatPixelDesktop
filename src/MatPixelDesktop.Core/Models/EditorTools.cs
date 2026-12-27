using System.Globalization;
using System.Text.Json;

namespace MatPixelDesktop.Core.Models;

// The tools of the editor, which this program draws itself: docs/HOST.md of MatPixel, "Parts the app draws", part "tools". The editor sends all of it; nothing is made up here.

/// <summary>One of several things to choose from.</summary>
/// <param name="Group">The heading it stands under.</param>
/// <param name="Swatch">In a form: white, back or none.</param>
/// <param name="Shape">In a form, of a size: wide, square or tall; <paramref name="Detail"/> is the size itself.</param>
public sealed record ToolChoice(string Value, string Text, string? Icon = null, string? Group = null, string? Swatch = null, string? Detail = null, string? Shape = null);

/// <summary>An option of a tool, or a field of a form (<see cref="EditorForm"/>).</summary>
/// <param name="Kind">slider, number, choice, list, font, toggle, button or hint; in a form also switch, colour, text, steps, sizes, anchor, note, keys, histogram and curve.</param>
/// <param name="Times">What a slider writes is the value times this.</param>
/// <param name="Power">1: the value grows evenly with the slider; above 1 it grows faster.</param>
/// <param name="Digits">After the point.</param>
/// <param name="Signed">A plus is written too.</param>
/// <param name="Pair">Stands beside the next one that has it.</param>
/// <param name="Most">So many letters.</param>
public sealed record ToolOption(string Kind, string Label = "", string Key = "", double Min = 0, double Max = 0, double Step = 1, string Unit = "", double Times = 1, double Power = 1, string? Icon = null, IReadOnlyList<ToolChoice>? Options = null,
    int Digits = 0, bool Signed = false, bool Pair = false, string? Placeholder = null, int Most = 120, string? Title = null, IReadOnlyList<KeyGroup>? Groups = null)
{
    /// <summary>The value at a place of the slider, 0 to 1.</summary>
    public double ValueAt(double place) => Fit(Min + (Max - Min) * Math.Pow(Math.Clamp(place, 0, 1), Power));

    public double PlaceOf(double value) => Math.Pow(Math.Clamp((value - Min) / (Max - Min), 0, 1), 1 / Power);

    /// <summary>In its limits, and on one of its steps.</summary>
    public double Fit(double value) => Math.Clamp(Math.Round(Math.Round(value / Step, MidpointRounding.AwayFromZero) * Step, 6), Min, Max);

    /// <summary>"24 px", "80 %", "+12°", "−5", "1.25".</summary>
    public string Write(double value)
    {
        var by = Math.Pow(10, Digits);
        var size = Math.Round(Math.Round(Math.Abs(value * Times) * by, 6), MidpointRounding.AwayFromZero) / by;
        return (size == 0 ? "" : value < 0 ? "−" : Signed ? "+" : "") + size.ToString("F" + Digits, CultureInfo.InvariantCulture) + (Unit is "" or "°" ? Unit : " " + Unit);
    }

    /// <summary>It can be drawn: a slider needs a way, a list something to choose.</summary>
    public bool IsWhole => Kind switch
    {
        "slider" or "number" => Key.Length > 0 && Max > Min && Step > 0 && Power > 0,
        "choice" or "list" or "font" or "steps" or "sizes" or "curve" => Key.Length > 0 && Options is { Count: > 0 } && !Options.Contains(null!),
        "anchor" => Key.Length > 0 && Options is { Count: 9 } && !Options.Contains(null!),
        "keys" => Groups is not null && Groups.All(group => group?.Rows.Contains(null!) == false),
        "hint" or "histogram" => true,
        _ => Key.Length > 0
    };
}

/// <param name="Hint">"Pinsel (B)".</param>
public sealed record EditorTool(string Id, string Text, string Icon, string Hint, IReadOnlyList<ToolOption> Options);

public sealed record ToolSet(IReadOnlyList<EditorTool> Tools);

/// <summary>One of the two colours; <paramref name="On"/>: the panel changes this one.</summary>
public sealed record ToolColour(string Id, string Text, string Colour, bool On);

/// <summary>Colour or layers, which open over a narrow page.</summary>
public sealed record ToolPanel(string Id, string Text, string Icon, bool On);

/// <param name="N">The last order the page has carried out.</param>
/// <param name="Id">The tool in the hand.</param>
/// <param name="Values">The values of its options, by their keys.</param>
/// <param name="Hidden">Options that have no use now.</param>
/// <param name="On">Buttons that are pressed.</param>
/// <param name="Zoom">"100 %".</param>
/// <param name="Bare">All bars are hidden; the page has the button that brings them back.</param>
public sealed record ToolState(int N, string Id, IReadOnlyDictionary<string, JsonElement> Values, IReadOnlyList<string> Hidden, IReadOnlyList<string> On, string Zoom, IReadOnlyList<ToolColour> Colours, IReadOnlyList<ToolPanel> Panels, bool Bare);
