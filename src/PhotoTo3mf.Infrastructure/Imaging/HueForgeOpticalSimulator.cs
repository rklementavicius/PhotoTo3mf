using PhotoTo3mf.Domain.Models;

namespace PhotoTo3mf.Infrastructure.Imaging;

public readonly record struct HueForgeLayerEntry(
    int LayerNumber,
    float HeightMm,
    int TopSlotIndex,
    RgbColor SimulatedRgb,
    CieLabColor SimulatedLab);

public readonly record struct HueForgeBand(
    FilamentSlot Filament,
    float StartHeightMm,
    float EndHeightMm,
    int StartLayer);

public static class HueForgeOpticalSimulator
{
    // Reflected-light double-pass optical factor (light passes down + reflects back up through top filament)
    private const float OpticalK = 3.6f;

    public static List<HueForgeBand> ResolveBands(
        IReadOnlyList<FilamentSlot> activeFilaments,
        float baseMinHeightMm,
        float totalMaxHeightMm,
        float firstLayerMm,
        float layerHeightMm)
    {
        int count = activeFilaments.Count;
        if (count == 0)
            return [];

        float minH = MathF.Max(firstLayerMm, SnapToLayer(baseMinHeightMm, firstLayerMm, layerHeightMm));
        float maxH = MathF.Max(minH + layerHeightMm * Math.Max(2, count), SnapToLayer(totalMaxHeightMm, firstLayerMm, layerHeightMm));

        // Check if user specified custom ascending SwapHeightMm values
        bool hasCustomSwaps = count > 1 && activeFilaments.Skip(1).Any(f => f.SwapHeightMm > firstLayerMm);

        var starts = new float[count];
        starts[0] = 0f;

        if (hasCustomSwaps)
        {
            for (int i = 1; i < count; i++)
            {
                float snapped = SnapToLayer(activeFilaments[i].SwapHeightMm, firstLayerMm, layerHeightMm);
                float minAllowed = i == 1 ? minH : starts[i - 1] + layerHeightMm;
                float maxAllowed = maxH - (count - i) * layerHeightMm;
                starts[i] = Math.Clamp(snapped, minAllowed, MathF.Max(minAllowed, maxAllowed));
            }
        }
        else if (count == 2)
        {
            // 2-color HueForge (e.g. Black -> White Grayscale):
            // Base dark color covers floor + 2 solid shadow layers, leaving the entire upper relief
            // for smooth translucent white shading (just like MakerWorld HueForge bookmarks!).
            float swapZ = SnapToLayer(minH + layerHeightMm * 2f, firstLayerMm, layerHeightMm);
            starts[1] = Math.Clamp(swapZ, minH + layerHeightMm, maxH - layerHeightMm);
        }
        else
        {
            // 3-4 color HueForge: give the topmost light/white filament slightly more Z span (~38%)
            // so bright highlights reach clean crisp white instead of stopping at mid-gray.
            float reliefSpan = MathF.Max(layerHeightMm * count, maxH - minH);
            float[] fractions = count == 3
                ? [0f, 0.22f, 0.58f]
                : [0f, 0.16f, 0.38f, 0.62f];

            for (int i = 1; i < count; i++)
            {
                float raw = minH + reliefSpan * fractions[i];
                float snapped = SnapToLayer(raw, firstLayerMm, layerHeightMm);
                float minAllowed = i == 1 ? minH + layerHeightMm : starts[i - 1] + layerHeightMm;
                starts[i] = Math.Clamp(snapped, minAllowed, maxH - (count - i) * layerHeightMm);
            }
        }

        var bands = new List<HueForgeBand>(count);
        for (int i = 0; i < count; i++)
        {
            float bandStart = starts[i];
            float bandEnd = i < count - 1 ? starts[i + 1] : maxH;
            int startLayer = HeightToLayerNumber(bandStart, firstLayerMm, layerHeightMm);
            bands.Add(new HueForgeBand(activeFilaments[i], bandStart, bandEnd, startLayer));
        }

        return bands;
    }

    public static List<HueForgeLayerEntry> BuildLayerLut(
        IReadOnlyList<HueForgeBand> bands,
        float baseMinHeightMm,
        float totalMaxHeightMm,
        float firstLayerMm,
        float layerHeightMm)
    {
        if (bands.Count == 0)
            return [];

        float minH = MathF.Max(firstLayerMm, SnapToLayer(baseMinHeightMm, firstLayerMm, layerHeightMm));
        float maxH = MathF.Max(minH + layerHeightMm, bands[^1].EndHeightMm);

        int minLayer = HeightToLayerNumber(minH, firstLayerMm, layerHeightMm);
        int maxLayer = HeightToLayerNumber(maxH, firstLayerMm, layerHeightMm);

        var linearColors = bands.Select(b =>
        {
            RgbColor rgb = RgbColor.FromHex(b.Filament.HexColor);
            return (
                R: CieLabColor.SrgbToLinear(rgb.R / 255f),
                G: CieLabColor.SrgbToLinear(rgb.G / 255f),
                B: CieLabColor.SrgbToLinear(rgb.B / 255f),
                Td: Math.Clamp(b.Filament.TransmissionDistanceMm, 0.15f, 15f)
            );
        }).ToArray();

        var lut = new List<HueForgeLayerEntry>(Math.Max(1, maxLayer - minLayer + 1));

        for (int layer = minLayer; layer <= maxLayer; layer++)
        {
            float z = LayerNumberToHeight(layer, firstLayerMm, layerHeightMm);
            if (z > maxH + 0.001f)
                z = maxH;

            // Start from bottom band solid color
            float cr = linearColors[0].R;
            float cg = linearColors[0].G;
            float cb = linearColors[0].B;
            int topSlot = bands[0].Filament.SlotIndex;

            for (int b = 1; b < bands.Count; b++)
            {
                if (z <= bands[b].StartHeightMm + 1e-4f)
                    break;

                float dt = MathF.Min(z, bands[b].EndHeightMm) - bands[b].StartHeightMm;
                if (dt <= 0f)
                    continue;

                float alpha = 1f - MathF.Exp(-OpticalK * dt / linearColors[b].Td);
                cr = cr * (1f - alpha) + linearColors[b].R * alpha;
                cg = cg * (1f - alpha) + linearColors[b].G * alpha;
                cb = cb * (1f - alpha) + linearColors[b].B * alpha;
                topSlot = bands[b].Filament.SlotIndex;
            }

            var simRgb = new RgbColor(
                (byte)Math.Clamp(MathF.Round(CieLabColor.LinearToSrgb(cr) * 255f), 0, 255),
                (byte)Math.Clamp(MathF.Round(CieLabColor.LinearToSrgb(cg) * 255f), 0, 255),
                (byte)Math.Clamp(MathF.Round(CieLabColor.LinearToSrgb(cb) * 255f), 0, 255));

            lut.Add(new HueForgeLayerEntry(
                layer,
                MathF.Round(z, 3),
                topSlot,
                simRgb,
                CieLabColor.FromRgb(simRgb)));
        }

        return lut;
    }

    public static float SnapToLayer(float heightMm, float firstLayerMm, float layerHeightMm)
    {
        if (heightMm <= firstLayerMm)
            return MathF.Round(firstLayerMm, 3);

        int extraLayers = (int)MathF.Round((heightMm - firstLayerMm) / layerHeightMm);
        return MathF.Round(firstLayerMm + Math.Max(0, extraLayers) * layerHeightMm, 3);
    }

    public static int HeightToLayerNumber(float heightMm, float firstLayerMm, float layerHeightMm)
    {
        if (heightMm <= 0.001f)
            return 1;
        if (heightMm <= firstLayerMm + 0.001f)
            return 1;

        return 1 + (int)MathF.Round((heightMm - firstLayerMm) / layerHeightMm);
    }

    public static float LayerNumberToHeight(int layerNumber, float firstLayerMm, float layerHeightMm)
    {
        if (layerNumber <= 1)
            return firstLayerMm;
        return firstLayerMm + (layerNumber - 1) * layerHeightMm;
    }
}
