using Avalonia.Input;

namespace MatPixelDesktop.Controls;

/// <summary>Keys by the names the editor has for them: "ctrl+shift+x" (ctrl is ⌘ on a Mac), "f2", "delete", as in <c>KeyboardEvent.key</c>.</summary>
internal static class EditorKeys
{
    private static readonly Dictionary<string, Key> Names = new()
    {
        ["+"] = Key.OemPlus, ["-"] = Key.OemMinus, ["delete"] = Key.Delete, ["backspace"] = Key.Back
    };

    private static KeyModifiers Main => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>The command of a key the window got instead of the page. Tab, Enter, Escape and the arrows stay with the window.</summary>
    public static string? CommandOf(KeyEventArgs e, IReadOnlyDictionary<string, string> keys)
    {
        // AltGr writes characters.
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control | KeyModifiers.Alt) || NameOf(e) is not { } name) return null;
        var start = (e.KeyModifiers.HasFlag(Main) ? "ctrl+" : "") + (e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? "alt+" : "");
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Shift)) return keys.GetValueOrDefault(start + name);
        // Shift is only left out for a character that needs it.
        return keys.GetValueOrDefault(start + "shift+" + name) ?? (name.Length == 1 && !char.IsAsciiLetter(name[0]) ? keys.GetValueOrDefault(start + name) : null);
    }

    private static string? NameOf(KeyEventArgs e) => e.Key switch
    {
        >= Key.A and <= Key.Z => ((char)('a' + (e.Key - Key.A))).ToString(),
        >= Key.D0 and <= Key.D9 when e.KeyModifiers is KeyModifiers.None || e.KeyModifiers == Main => ((char)('0' + (e.Key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => ((char)('0' + (e.Key - Key.NumPad0))).ToString(),
        >= Key.F1 and <= Key.F12 => "f" + (1 + (e.Key - Key.F1)),
        Key.Add => "+",
        Key.Subtract => "-",
        Key.Delete => "delete",
        Key.Back => "backspace",
        Key.Tab or Key.Enter or Key.Escape or Key.Space or Key.Up or Key.Down or Key.Left or Key.Right => null,
        _ => e.KeySymbol is { Length: 1 } symbol && !char.IsControl(symbol[0]) ? symbol.ToLowerInvariant() : Names.FirstOrDefault(pair => pair.Value == e.Key).Key
    };

    /// <summary>For the menu bar of a Mac. Only what no field could mean: a plain letter there would be taken from every text.</summary>
    public static KeyGesture? GestureOf(string? name)
    {
        if (name is null) return null;
        var parts = name.EndsWith("++", StringComparison.Ordinal) ? [.. name[..^2].Split('+'), "+"] : name.Split('+');
        var modifiers = KeyModifiers.None;
        foreach (var part in parts[..^1]) modifiers |= part switch { "ctrl" => Main, "shift" => KeyModifiers.Shift, _ => KeyModifiers.Alt };
        var last = parts[^1];
        if (last.Length > 1 && last[0] == 'f' && int.TryParse(last[1..], out var number)) return new KeyGesture(Key.F1 + (number - 1), modifiers);
        if (!modifiers.HasFlag(Main)) return null;
        if (last.Length == 1 && char.IsAsciiLetter(last[0])) return new KeyGesture(Key.A + (last[0] - 'a'), modifiers);
        if (last.Length == 1 && char.IsAsciiDigit(last[0])) return new KeyGesture(Key.D0 + (last[0] - '0'), modifiers);
        return Names.TryGetValue(last, out var key) ? new KeyGesture(key, modifiers) : null;
    }
}
