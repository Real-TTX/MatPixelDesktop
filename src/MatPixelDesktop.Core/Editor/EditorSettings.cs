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
        public string Stamp => Value is null ? "" : Changed.UtcTicks.ToString("x", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The page has saved something. Any thread.</summary>
    public event Action? Saved;
    /// <summary>Something came from another computer. Any thread.</summary>
    public event Action<Kept>? Taken;

    public Kept Read() => _file.Read();

    public string Save(JsonElement value)
    {
        var kept = _file.Update(before =>
        {
            var now = time.GetUtcNow();
            // Two in the same moment are two all the same.
            return new Kept { Value = value.Clone(), Changed = now > before.Changed ? now : before.Changed.AddTicks(1) };
        });
        Saved?.Invoke();
        return kept.Stamp;
    }

    /// <summary>Takes over what another computer has saved, when it is newer than what is here.</summary>
    public void Take(JsonElement value, DateTimeOffset changed)
    {
        var isNew = false;
        var kept = _file.Update(before => (isNew = changed > before.Changed) ? new Kept { Value = value.Clone(), Changed = changed } : before);
        if (isNew) Taken?.Invoke(kept);
    }
}
