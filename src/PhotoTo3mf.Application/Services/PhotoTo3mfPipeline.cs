using System.Runtime.InteropServices;
using PhotoTo3mf.Application.Interfaces;
using PhotoTo3mf.Domain.Models;

namespace PhotoTo3mf.Application.Services;

public sealed class PhotoTo3mfPipeline(
    IImageProcessingService imageProcessing,
    IMeshGeneratorService meshGenerator,
    IThreeMfExporter exporter) : IPhotoTo3mfPipeline
{
    public ServiceResult<AnalyzeImageResult> AnalyzeImage(byte[] imageBytes, int maxColors)
    {
        if (imageBytes is null || imageBytes.Length == 0)
            return ServiceResult<AnalyzeImageResult>.Fail("Image payload is empty.");

        try
        {
            int clamped = Math.Clamp(maxColors, 1, 4);
            var palette = imageProcessing.ExtractOptimalPalette(imageBytes, clamped);
            // Quick dimension probe via minimal settings is handled inside ExtractOptimalPalette?
            // Let's keep it clean: run lightweight dimensions check via ProcessImage? No, faster:
            // Let's return palette directly; frontend already knows image dimensions, or we expose them.
            return ServiceResult<AnalyzeImageResult>.Ok(new AnalyzeImageResult(0, 0, palette));
        }
        catch (Exception ex)
        {
            return ServiceResult<AnalyzeImageResult>.Fail($"Failed to analyze image: {ex.Message}");
        }
    }

    public ServiceResult<ConversionPreviewResult> GeneratePreview(byte[] imageBytes, ConversionSettings settings)
    {
        if (imageBytes is null || imageBytes.Length == 0)
            return ServiceResult<ConversionPreviewResult>.Fail("Image payload is empty.");

        try
        {
            settings.Clamp();
            // Keep interactive 3D preview fast & low-VRAM (<= 190 px) while allowing up to 500 px Ultra HD on .3mf export!
            ConversionSettings previewSettings = settings.GridResolution <= 190
                ? settings
                : new ConversionSettings
                {
                    Mode = settings.Mode,
                    MaxColors = settings.MaxColors,
                    WidthMm = settings.WidthMm,
                    GridResolution = 190,
                    LayerHeightMm = settings.LayerHeightMm,
                    FirstLayerHeightMm = settings.FirstLayerHeightMm,
                    BaseThicknessMm = settings.BaseThicknessMm,
                    ColorThicknessMm = settings.ColorThicknessMm,
                    BaseFilamentSlot = settings.BaseFilamentSlot,
                    Shape = settings.Shape,
                    CornerRadiusPercent = settings.CornerRadiusPercent,
                    KeychainHole = settings.KeychainHole,
                    KeychainHoleDiameterMm = settings.KeychainHoleDiameterMm,
                    Dithering = settings.Dithering,
                    HueForgeMapping = settings.HueForgeMapping,
                    HueForgeSingleMesh = settings.HueForgeSingleMesh,
                    DespecklePasses = settings.DespecklePasses,
                    Contrast = settings.Contrast,
                    Brightness = settings.Brightness,
                    Gamma = settings.Gamma,
                    Sharpness = settings.Sharpness,
                    LocalContrast = settings.LocalContrast,
                    HeightSmoothing = settings.HeightSmoothing,
                    CropZoom = settings.CropZoom,
                    CropOffsetX = settings.CropOffsetX,
                    CropOffsetY = settings.CropOffsetY,
                    InvertHeight = settings.InvertHeight,
                    Filaments = settings.Filaments
                };

            ProcessedImageData processed = imageProcessing.ProcessImage(imageBytes, previewSettings);
            List<TriangleMesh> parts = meshGenerator.GenerateMeshes(processed, previewSettings);

            bool allWatertight = parts.Count > 0 && parts.All(p => p.VerifyManifold().IsWatertight);

            var partDtos = new List<PreviewMeshPartDto>(parts.Count);
            int totalVerts = 0;
            int totalTris = 0;

            foreach (TriangleMesh mesh in parts)
            {
                totalVerts += mesh.Vertices.Count;
                totalTris += mesh.Triangles.Count;

                float[] positions = new float[mesh.Vertices.Count * 3];
                for (int i = 0; i < mesh.Vertices.Count; i++)
                {
                    Vec3 v = mesh.Vertices[i];
                    int offset = i * 3;
                    positions[offset] = v.X;
                    positions[offset + 1] = v.Y;
                    positions[offset + 2] = v.Z;
                }

                uint[] indices = new uint[mesh.Triangles.Count * 3];
                for (int i = 0; i < mesh.Triangles.Count; i++)
                {
                    Tri t = mesh.Triangles[i];
                    int offset = i * 3;
                    indices[offset] = (uint)t.V0;
                    indices[offset + 1] = (uint)t.V1;
                    indices[offset + 2] = (uint)t.V2;
                }

                string posBase64 = Convert.ToBase64String(MemoryMarshal.AsBytes(positions.AsSpan()));
                string idxBase64 = Convert.ToBase64String(MemoryMarshal.AsBytes(indices.AsSpan()));

                string? colorsBase64 = null;
                if (mesh.VertexColors.Count == mesh.Vertices.Count)
                {
                    byte[] rgb = new byte[mesh.VertexColors.Count * 3];
                    for (int i = 0; i < mesh.VertexColors.Count; i++)
                    {
                        RgbColor c = mesh.VertexColors[i];
                        int offset = i * 3;
                        rgb[offset] = c.R;
                        rgb[offset + 1] = c.G;
                        rgb[offset + 2] = c.B;
                    }
                    colorsBase64 = Convert.ToBase64String(rgb);
                }

                partDtos.Add(new PreviewMeshPartDto(
                    mesh.SlotIndex,
                    mesh.Name,
                    mesh.Material,
                    mesh.HexColor,
                    mesh.Vertices.Count,
                    mesh.Triangles.Count,
                    posBase64,
                    idxBase64,
                    colorsBase64));
            }

            string dataUrl = $"data:image/png;base64,{Convert.ToBase64String(processed.SimulatedPreviewPng)}";

            return ServiceResult<ConversionPreviewResult>.Ok(new ConversionPreviewResult(
                dataUrl,
                processed.WidthMm,
                processed.HeightMm,
                processed.TotalHeightMm,
                processed.TotalLayers,
                processed.GridWidth,
                processed.GridHeight,
                totalVerts,
                totalTris,
                allWatertight,
                processed.ResolvedFilaments,
                processed.SwapSchedule,
                partDtos));
        }
        catch (Exception ex)
        {
            return ServiceResult<ConversionPreviewResult>.Fail($"Failed to generate preview: {ex.Message}");
        }
    }

    public ServiceResult<ExportThreeMfResult> ExportThreeMf(byte[] imageBytes, string? fileNameBase, ConversionSettings settings)
    {
        if (imageBytes is null || imageBytes.Length == 0)
            return ServiceResult<ExportThreeMfResult>.Fail("Image payload is empty.");

        try
        {
            settings.Clamp();
            ProcessedImageData processed = imageProcessing.ProcessImage(imageBytes, settings);
            List<TriangleMesh> parts = meshGenerator.GenerateMeshes(processed, settings);

            if (parts.Count == 0)
                return ServiceResult<ExportThreeMfResult>.Fail("No printable geometry was generated from this image.");

            string safeBase = SanitizeFileName(fileNameBase);
            var model = new GeneratedModel
            {
                ModelName = safeBase,
                Processed = processed,
                Parts = parts
            };

            byte[] archive = exporter.ExportToThreeMf(model, settings);

            return ServiceResult<ExportThreeMfResult>.Ok(new ExportThreeMfResult(
                $"{safeBase}_{settings.Mode}.3mf",
                archive,
                model.TotalTriangles,
                parts.Count));
        }
        catch (Exception ex)
        {
            return ServiceResult<ExportThreeMfResult>.Fail($"Failed to export 3MF: {ex.Message}");
        }
    }

    private static string SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "PhotoTo3mf_Model";

        string stem = Path.GetFileNameWithoutExtension(name.Trim());
        var chars = stem.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray();
        string cleaned = new string(chars).Trim('_');
        return string.IsNullOrEmpty(cleaned) ? "PhotoTo3mf_Model" : cleaned[..Math.Min(cleaned.Length, 48)];
    }
}
