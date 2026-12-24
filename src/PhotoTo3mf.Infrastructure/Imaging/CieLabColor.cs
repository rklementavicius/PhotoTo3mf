using PhotoTo3mf.Domain.Models;

namespace PhotoTo3mf.Infrastructure.Imaging;

public readonly record struct CieLabColor(float L, float A, float B)
{
    public static CieLabColor FromRgb(RgbColor rgb)
    {
        float r = SrgbToLinear(rgb.R / 255f);
        float g = SrgbToLinear(rgb.G / 255f);
        float b = SrgbToLinear(rgb.B / 255f);

        // sRGB D65 -> XYZ
        float x = (r * 0.4124564f + g * 0.3575761f + b * 0.1804375f) / 0.95047f;
        float y = (r * 0.2126729f + g * 0.7151522f + b * 0.0721750f);
        float z = (r * 0.0193339f + g * 0.1191920f + b * 0.9503041f) / 1.08883f;

        float fx = LabF(x);
        float fy = LabF(y);
        float fz = LabF(z);

        return new CieLabColor(
            116f * fy - 16f,
            500f * (fx - fy),
            200f * (fy - fz));
    }

    public static float DeltaESquared(CieLabColor c1, CieLabColor c2)
    {
        float dl = c1.L - c2.L;
        float da = c1.A - c2.A;
        float db = c1.B - c2.B;
        return dl * dl + da * da + db * db;
    }

    public static float SrgbToLinear(float c) =>
        c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    public static float LinearToSrgb(float c)
    {
        c = Math.Clamp(c, 0f, 1f);
        return c <= 0.0031308f ? 12.92f * c : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
    }

    private static float LabF(float t) =>
        t > 0.0088564516f ? MathF.Cbrt(t) : (7.787037f * t) + (16f / 116f);
}
