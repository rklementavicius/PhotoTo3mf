namespace PhotoTo3mf.Domain.Models;

public sealed record ThreeMfSlotInfo(
    int SourceSlot,
    string Name,
    string HexColor,
    string Material,
    string UsageSummary);

public sealed record ThreeMfPartInfo(
    string ObjectId,
    string PartId,
    string Name,
    int Extruder,
    int TriangleCount);

public sealed class ThreeMfLayerSwapInfo
{
    public float TopZMm { get; set; }
    public int Extruder { get; set; } = 2;
    public string HexColor { get; set; } = "#FFFFFF";
}

public sealed class ThreeMfRemapSlotMapping
{
    public int SourceSlot { get; set; } = 1;
    public int TargetSlot { get; set; } = 1; // 1..4 (ACE Pro slot)
    public string TargetHexColor { get; set; } = "#FFFFFF";
    public string TargetMaterial { get; set; } = "PLA";
    public string TargetName { get; set; } = "Filament";
}

public sealed class ThreeMfRemapRequest
{
    public List<ThreeMfRemapSlotMapping> SlotMappings { get; set; } = [];
    public List<ThreeMfLayerSwapInfo>? LayerSwaps { get; set; }
    public bool PaintZLayersOntoMesh { get; set; } = true;
    public bool StripPrinterProfile { get; set; } = false;
}
