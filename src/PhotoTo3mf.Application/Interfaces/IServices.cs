using PhotoTo3mf.Domain.Models;

namespace PhotoTo3mf.Application.Interfaces;

public interface IImageProcessingService
{
    List<FilamentSlot> ExtractOptimalPalette(byte[] imageBytes, int maxColors);
    ProcessedImageData ProcessImage(byte[] imageBytes, ConversionSettings settings);
}

public interface IMeshGeneratorService
{
    List<TriangleMesh> GenerateMeshes(ProcessedImageData processed, ConversionSettings settings);
}

public interface IThreeMfExporter
{
    byte[] ExportToThreeMf(GeneratedModel model, ConversionSettings settings);
}

public interface IFilamentPresetService
{
    IReadOnlyList<FilamentPreset> GetPresets();
    IReadOnlyList<FilamentCatalogItem> GetCatalog();
}

public sealed record AnalyzeImageResult(
    int OriginalWidth,
    int OriginalHeight,
    List<FilamentSlot> SuggestedFilaments);

public sealed record PreviewMeshPartDto(
    int SlotIndex,
    string Name,
    string Material,
    string HexColor,
    int VertexCount,
    int TriangleCount,
    string PositionsBase64, // Little-endian Float32Array [x,y,z,...]
    string IndicesBase64,   // Little-endian Uint32Array [v0,v1,v2,...]
    string? VertexColorsBase64 = null); // Optional Uint8Array [r,g,b,...] for HueForge optical preview

public sealed record ConversionPreviewResult(
    string SimulatedPreviewDataUrl,
    float WidthMm,
    float HeightMm,
    float TotalHeightMm,
    int TotalLayers,
    int GridWidth,
    int GridHeight,
    int TotalVertices,
    int TotalTriangles,
    bool AllPartsWatertight,
    List<FilamentSlot> ResolvedFilaments,
    List<SwapInstruction> SwapSchedule,
    List<PreviewMeshPartDto> Parts);

public sealed record ExportThreeMfResult(
    string FileName,
    byte[] Content,
    int TotalTriangles,
    int PartCount);

public interface IPhotoTo3mfPipeline
{
    ServiceResult<AnalyzeImageResult> AnalyzeImage(byte[] imageBytes, int maxColors);
    ServiceResult<ConversionPreviewResult> GeneratePreview(byte[] imageBytes, ConversionSettings settings);
    ServiceResult<ExportThreeMfResult> ExportThreeMf(byte[] imageBytes, string? fileNameBase, ConversionSettings settings);
}
