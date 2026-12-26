using System.Text.Json;
using MatPixelDesktop.Core.Infrastructure;

namespace MatPixelDesktop.Core.Editor;

/// <summary>What the editor remembers of its tools, colours and arrangement. MatPixel only keeps it: what is in it the page knows, and it checks every value.</summary>
public sealed class EditorSettings(string file, TimeProvider time)
{
    public const int Limit = 64 * 1024;
    private readonly JsonFile<Kept> _file = new(file);

    /// <summary>In the file as an object, for whoever looks into it.</summary>
    public sealed record Kept
    {
        public JsonElement? Value { get; init; }
        public DateTimeOffset Changed { get; init; }
        /// <summary>Changes with every value.</summary>
        public string Stamp { get; init; } = "";

        internal bool Is(JsonElement value) => Value is { } own && JsonElement.DeepEquals(own, value);
        internal static Kept Of(JsonElement value, DateTimeOffset changed) => new() { Value = value.Clone(), Changed = changed, Stamp = changed.ToUnixTimeMilliseconds().ToString("x", System.Globalization.CultureInfo.InvariantCulture) };
    }

    /// <summary>The page has saved something else than before. Any thread.</summary>
    public event Action? Saved;
    /// <summary>Something came from another computer. Any thread.</summary>
    public event Action<Kept>? Taken;

    public Kept Read() => _file.Read();

    /// <returns>The new stamp; the old one when nothing has changed.</returns>
    public string Save(JsonElement value)
    {
        var isNew = false;
        var kept = _file.Update(before =>
        {
            if (!(isNew = !before.Is(value))) return before;
            var now = Whole(time.GetUtcNow());
            // Two in the same moment are two all the same, and the clock of the other computer may be ahead.
            return Kept.Of(value, now > before.Changed ? now : before.Changed.AddMilliseconds(1));
        });
        if (isNew) Saved?.Invoke();
        return kept.Stamp;
    }

    /// <summary>Takes over what another computer has saved, when it is newer than what is here. That is no change of this computer: nothing goes out again.</summary>
    public void Take(JsonElement value, DateTimeOffset changed)
    {
        changed = Whole(changed);
        var isNew = false;
        var kept = _file.Update(before =>
        {
            if (changed <= before.Changed) return before;
            isNew = !before.Is(value);
            // The same value at a later moment: for the page it is still the one it has.
            return isNew ? Kept.Of(value, changed) : before with { Changed = changed };
        });
        if (isNew) Taken?.Invoke(kept);
    }

    /// <summary>Without the parts of a millisecond: a moment is the same one when it comes back from MatCloud.</summary>
    private static DateTimeOffset Whole(DateTimeOffset moment) => DateTimeOffset.FromUnixTimeMilliseconds(moment.ToUnixTimeMilliseconds());
}
