namespace PhotoTo3mf.Domain.Models;

public sealed record SwapInstruction(
    int SlotIndex,
    string FilamentName,
    string Material,
    string HexColor,
    int StartLayer,
    float StartHeightMm,
    float EndHeightMm,
    float CoveragePercent);

public sealed class ProcessedImageData
{
    public required int GridWidth { get; init; }
    public required int GridHeight { get; init; }
    public required float WidthMm { get; init; }
    public required float HeightMm { get; init; }
    public required float PixelSizeMm { get; init; }
    public required bool[] ActiveMask { get; init; }
    public required int[] ColorIndices { get; init; } // 0..N-1 into ResolvedFilaments, -1 if inactive
    public required float[] HeightMapMm { get; init; } // Total Z height per cell in mm
    public required RgbColor[] SimulatedPixels { get; init; }
    public required byte[] SimulatedPreviewPng { get; init; }
    public required byte[] ThumbnailPng { get; init; }
    public required List<FilamentSlot> ResolvedFilaments { get; init; }
    public required List<SwapInstruction> SwapSchedule { get; init; }
    public required float TotalHeightMm { get; init; }
    public required int TotalLayers { get; init; }
}

public sealed class GeneratedModel
{
    public required string ModelName { get; init; }
    public required ProcessedImageData Processed { get; init; }
    public required List<TriangleMesh> Parts { get; init; }
    public int TotalVertices => Parts.Sum(p => p.Vertices.Count);
    public int TotalTriangles => Parts.Sum(p => p.Triangles.Count);
}

public sealed record FilamentCatalogItem(
    string Id,
    string Name,
    string Material,
    string HexColor,
    float TransmissionDistanceMm,
    string Group);

public sealed record FilamentPreset(
    string Id,
    string Name,
    string Category,
    string Material,
    string Description,
    List<FilamentSlot> Filaments);

public sealed class ServiceResult<T>
{
    public bool IsSuccess { get; private init; }
    public T? Value { get; private init; }
    public string? Error { get; private init; }
    public int StatusCode { get; private init; }

    public static ServiceResult<T> Ok(T value) => new()
    {
        IsSuccess = true,
        Value = value,
        StatusCode = 200
    };

    public static ServiceResult<T> Fail(string error, int statusCode = 400) => new()
    {
        IsSuccess = false,
        Error = error,
        StatusCode = statusCode
    };
}
