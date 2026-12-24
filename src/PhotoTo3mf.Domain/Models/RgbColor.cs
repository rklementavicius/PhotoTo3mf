using System.Globalization;

namespace PhotoTo3mf.Domain.Models;

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    public string ToHexWithAlpha(byte alpha = 255) => $"#{R:X2}{G:X2}{B:X2}{alpha:X2}";

    public float RelativeLuminance()
    {
        static float Linearize(byte c)
        {
            float v = c / 255f;
            return v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
        }

        return 0.2126f * Linearize(R) + 0.7152f * Linearize(G) + 0.0722f * Linearize(B);
    }

    public static RgbColor FromHex(string? hex, RgbColor fallback = default)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return fallback;

        string cleaned = hex.Trim();
        if (cleaned.StartsWith('#'))
            cleaned = cleaned[1..];

        if (cleaned.Length == 3)
        {
            cleaned = string.Create(6, cleaned, static (dst, src) =>
            {
                dst[0] = dst[1] = src[0];
                dst[2] = dst[3] = src[1];
                dst[4] = dst[5] = src[2];
            });
        }

        ReadOnlySpan<char> span = cleaned.AsSpan();

        if (span.Length < 6)
            return fallback;

        if (byte.TryParse(span[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
            byte.TryParse(span[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
            byte.TryParse(span[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return new RgbColor(r, g, b);
        }

        return fallback;
    }

    public static RgbColor Lerp(RgbColor a, RgbColor b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new RgbColor(
            (byte)Math.Clamp(MathF.Round(a.R + (b.R - a.R) * t), 0, 255),
            (byte)Math.Clamp(MathF.Round(a.G + (b.G - a.G) * t), 0, 255),
            (byte)Math.Clamp(MathF.Round(a.B + (b.B - a.B) * t), 0, 255));
    }
}
