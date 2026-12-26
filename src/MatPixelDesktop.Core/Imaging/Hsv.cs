using System.Globalization;

namespace MatPixelDesktop.Core.Imaging;

/// <summary>A colour as a wheel shows it, calculated as in core/color.js of MatPixel: both sides must mean the same.</summary>
/// <param name="Hue">0 to 360.</param>
/// <param name="Saturation">0 to 1, like <paramref name="Light"/>.</param>
public readonly record struct Hsv(double Hue, double Saturation, double Light)
{
    /// <summary>"#ff5470", "ff5470" or "#f57"; null for anything else.</summary>
    public static string? Hex(string? text)
    {
        var digits = (text ?? "").Trim().TrimStart('#');
        if (digits.Length == 3) digits = string.Concat(digits.Select(digit => $"{digit}{digit}"));
        return digits.Length == 6 && digits.All(char.IsAsciiHexDigit) ? "#" + digits.ToLowerInvariant() : null;
    }

    /// <param name="hex">As <see cref="Hex"/> gives it.</param>
    /// <param name="hue">A grey has none: the wheel keeps this one.</param>
    public static Hsv From(string hex, double hue = 0)
    {
        double Part(int at) => int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var (r, g, b) = (Part(1), Part(3), Part(5));
        var (max, min) = (Math.Max(r, Math.Max(g, b)), Math.Min(r, Math.Min(g, b)));
        var d = max - min;
        if (d > 0) hue = 60 * (max == r ? ((g - b) / d + 6) % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4);
        return new Hsv(hue, max == 0 ? 0 : d / max, max / 255);
    }

    public string ToHex()
    {
        var (h, s, v) = this;
        int Part(double n)
        {
            var k = (n + h / 60) % 6;
            return (int)Math.Floor(255 * (v - v * s * Math.Max(0, Math.Min(k, Math.Min(4 - k, 1)))) + 0.5);
        }
        return $"#{Part(5):x2}{Part(3):x2}{Part(1):x2}";
    }
}
