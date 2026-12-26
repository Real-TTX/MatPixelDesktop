namespace MatPixelDesktop.Core.Models;

// Colour, layers and history of the editor, which this program draws itself: docs/HOST.md of MatPixel, "Parts the app draws", part "side". The editor sends all of it; nothing is made up here.

/// <summary>What stays the same: words, ways to mix a layer, buttons.</summary>
/// <param name="Text">The words by their names.</param>
/// <param name="Through">Comes before the <paramref name="Blends"/> for a group.</param>
/// <param name="Layers">The buttons below the layers; the one with the id "more" opens the menu of the active layer.</param>
public sealed record SideSet(IReadOnlyDictionary<string, string> Text, IReadOnlyList<ToolChoice> Blends, ToolChoice Through, HeadItem Swap, IReadOnlyList<HeadItem> Layers, IReadOnlyList<HeadItem> History)
{
    public string Say(string name) => Text.GetValueOrDefault(name, "");
}

/// <param name="Picture">The name of its small picture: what a mask shows never changes under it.</param>
public sealed record LayerMask(bool On, string Picture);

/// <summary>A layer as it stands in the list.</summary>
/// <param name="Depth">In how many groups it is.</param>
/// <param name="Icon">The sign of a layer without a picture of its own.</param>
/// <param name="Shown">False also when a group around it is hidden.</param>
/// <param name="Folded">Null for a layer that is no group.</param>
public sealed record LayerRow(string Id, string Name, int Depth, string? Icon, string Info, bool Visible, bool Shown, bool Locked, bool Effects, bool? Folded, string? Picture, LayerMask? Mask);

/// <param name="Blend">Like <paramref name="Opacity"/>, <paramref name="Group"/> and <paramref name="Menu"/> that of the active layer.</param>
/// <param name="Rows">What is to be seen, the topmost first.</param>
public sealed record LayerState(string Active, bool OnMask, string Blend, double Opacity, bool Group, IReadOnlyList<LayerRow> Rows, IReadOnlyList<HeadItem> Menu);

public sealed record HistoryStep(string Text, string Icon);

/// <param name="Index">Where the picture is; what comes after it has been undone.</param>
public sealed record HistoryState(int Index, IReadOnlyList<HistoryStep> Steps);

/// <summary>The most typical colours of the picture.</summary>
public sealed record Palette(IReadOnlyList<string> Colours);
