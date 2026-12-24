using PhotoTo3mf.Domain.Models;

namespace PhotoTo3mf.Application.Interfaces;

public sealed record ThreeMfInspectResult(
    string FileName,
    string DetectedFormat,
    bool HasProjectSettings,
    bool HasLayerSwaps,
    bool HasPaintColors,
    float WidthMm,
    float HeightMm,
    float DepthMm,
    int TotalTriangles,
    string? ThumbnailDataUrl,
    List<ThreeMfSlotInfo> Slots,
    List<ThreeMfPartInfo> Parts,
    List<ThreeMfLayerSwapInfo> LayerSwaps,
    List<PreviewMeshPartDto> PreviewParts);

public sealed record ThreeMfRemapExportResult(
    string FileName,
    byte[] Content);

public interface IThreeMfRemapperService
{
    ServiceResult<ThreeMfInspectResult> Inspect(byte[] archiveBytes, string fileName);
    ServiceResult<ThreeMfRemapExportResult> ApplyRemap(byte[] archiveBytes, string fileName, ThreeMfRemapRequest request);
}
