using PhotoTo3mf.Application.Interfaces;
using PhotoTo3mf.Domain.Enums;
using PhotoTo3mf.Domain.Models;
using PhotoTo3mf.Infrastructure.Imaging;

namespace PhotoTo3mf.Infrastructure.Geometry;

public sealed class MeshGeneratorService : IMeshGeneratorService
{
    public List<TriangleMesh> GenerateMeshes(ProcessedImageData processed, ConversionSettings settings)
    {
        return settings.Mode switch
        {
            ConversionMode.HueForgeLayered => GenerateHueForgeMeshes(processed, settings),
            ConversionMode.FlatMultiColor or ConversionMode.ReliefMultiColor => GenerateFlatOrReliefMeshes(processed, settings),
            _ => GenerateFlatOrReliefMeshes(processed, settings)
        };
    }

    private static List<TriangleMesh> GenerateFlatOrReliefMeshes(ProcessedImageData processed, ConversionSettings settings)
    {
        int w = processed.GridWidth;
        int h = processed.GridHeight;
        int total = w * h;
        var parts = new List<TriangleMesh>();

        float baseThickness = settings.BaseFilamentSlot > 0 ? settings.BaseThicknessMm : 0f;

        // 1. Optional solid backing plate (all active pixels from Z = 0 to Z = baseThickness)
        if (baseThickness >= 0.08f)
        {
            FilamentSlot baseFilament = processed.ResolvedFilaments
                .FirstOrDefault(f => f.SlotIndex == settings.BaseFilamentSlot)
                ?? processed.ResolvedFilaments[0];

            TriangleMesh baseMesh = WatertightGridMeshBuilder.BuildLayerMesh(
                w, h, processed.PixelSizeMm,
                processed.ActiveMask,
                zBottom: 0f,
                getCellTopZ: (_, _) => baseThickness,
                slotIndex: baseFilament.SlotIndex,
                name: $"BasePlate_Slot{baseFilament.SlotIndex}_{SanitizePartName(baseFilament.Name)}",
                hexColor: baseFilament.HexColor,
                material: baseFilament.Material);

            if (baseMesh.Triangles.Count > 0)
                parts.Add(baseMesh);
        }

        // 2. Per-color watertight meshes (1..4 parts)
        for (int c = 0; c < processed.ResolvedFilaments.Count; c++)
        {
            FilamentSlot filament = processed.ResolvedFilaments[c];
            var colorMask = new bool[total];
            bool hasPixels = false;

            for (int i = 0; i < total; i++)
            {
                if (processed.ActiveMask[i] && processed.ColorIndices[i] == c)
                {
                    colorMask[i] = true;
                    hasPixels = true;
                }
            }

            if (!hasPixels)
                continue;

            float colorTop = settings.Mode == ConversionMode.ReliefMultiColor
                ? baseThickness + filament.ReliefHeightMm
                : baseThickness + settings.ColorThicknessMm;

            TriangleMesh part = WatertightGridMeshBuilder.BuildLayerMesh(
                w, h, processed.PixelSizeMm,
                colorMask,
                zBottom: baseThickness,
                getCellTopZ: (_, _) => colorTop,
                slotIndex: filament.SlotIndex,
                name: $"Slot{filament.SlotIndex}_{SanitizePartName(filament.Name)}",
                hexColor: filament.HexColor,
                material: filament.Material);

            if (part.Triangles.Count > 0)
                parts.Add(part);
        }

        return parts;
    }

    private static List<TriangleMesh> GenerateHueForgeMeshes(ProcessedImageData processed, ConversionSettings settings)
    {
        int w = processed.GridWidth;
        int h = processed.GridHeight;
        int total = w * h;
        var parts = new List<TriangleMesh>();

        if (settings.HueForgeSingleMesh)
        {
            FilamentSlot first = processed.ResolvedFilaments[0];
            TriangleMesh single = WatertightGridMeshBuilder.BuildLayerMesh(
                w, h, processed.PixelSizeMm,
                processed.ActiveMask,
                zBottom: 0f,
                getCellTopZ: (gx, gy) => processed.HeightMapMm[gy * w + gx],
                slotIndex: first.SlotIndex,
                name: "HueForge_SingleMesh",
                hexColor: first.HexColor,
                getCellOpticalColor: (gx, gy) => processed.SimulatedPixels[gy * w + gx],
                material: first.Material);

            if (single.Triangles.Count > 0)
                parts.Add(single);
            return parts;
        }

        // True Multi-Part Z-Band 3MF: one watertight band mesh per filament slot!
        // When opened in Anycubic Slicer Next / OrcaSlicer, ACE Pro prints all 4 colors automatically with ZERO manual pauses!
        float minFloorMm = MathF.Max(settings.FirstLayerHeightMm, settings.BaseThicknessMm);
        float maxTotalMm = MathF.Max(minFloorMm + settings.LayerHeightMm * Math.Max(2, processed.ResolvedFilaments.Count), settings.ColorThicknessMm);

        List<HueForgeBand> bands = HueForgeOpticalSimulator.ResolveBands(
            processed.ResolvedFilaments,
            minFloorMm,
            maxTotalMm,
            settings.FirstLayerHeightMm,
            settings.LayerHeightMm);

        float threshold = MathF.Max(0.02f, settings.LayerHeightMm * 0.4f);

        foreach (HueForgeBand band in bands)
        {
            var bandMask = new bool[total];
            bool hasPixels = false;

            for (int i = 0; i < total; i++)
            {
                if (!processed.ActiveMask[i])
                    continue;

                // Bottom band covers all active pixels; upper bands cover pixels rising above band.StartHeightMm
                bool inBand = band.StartHeightMm <= 0.001f
                    ? true
                    : processed.HeightMapMm[i] >= band.StartHeightMm + threshold;

                if (inBand)
                {
                    bandMask[i] = true;
                    hasPixels = true;
                }
            }

            if (!hasPixels)
                continue;

            float zLow = band.StartHeightMm;
            float zHigh = band.EndHeightMm;

            TriangleMesh bandMesh = WatertightGridMeshBuilder.BuildLayerMesh(
                w, h, processed.PixelSizeMm,
                bandMask,
                zBottom: zLow,
                getCellTopZ: (gx, gy) => Math.Clamp(processed.HeightMapMm[gy * w + gx], zLow + settings.LayerHeightMm, zHigh),
                slotIndex: band.Filament.SlotIndex,
                name: $"Band_Slot{band.Filament.SlotIndex}_{SanitizePartName(band.Filament.Name)}_{zLow:0.00}-{zHigh:0.00}mm",
                hexColor: band.Filament.HexColor,
                getCellOpticalColor: (gx, gy) => processed.SimulatedPixels[gy * w + gx],
                material: band.Filament.Material);

            if (bandMesh.Triangles.Count > 0)
                parts.Add(bandMesh);
        }

        return parts;
    }

    private static string SanitizePartName(string name)
    {
        var chars = name.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray();
        string cleaned = new string(chars).Trim('_');
        return string.IsNullOrEmpty(cleaned) ? "Filament" : cleaned[..Math.Min(cleaned.Length, 28)];
    }
}
