using SkiaSharp;

namespace MatPixelDesktop.Core.Imaging;

/// <summary>The families installed on this computer, as the browser knows them: both ask the system the same way (DirectWrite, CoreText).</summary>
public static class Fonts
{
    /// <summary>Read each time somebody asks: a font may have been installed in the meantime.</summary>
    public static IReadOnlyList<string> Families()
    {
        using var fonts = SKFontManager.CreateDefault();
        // "@…" are the ones for vertical writing, "…" with a dot the ones macOS keeps for itself.
        return [.. fonts.FontFamilies.Where(name => name.Length > 0 && name[0] is not '@' and not '.').Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)];
    }
}
