using PhotoTo3mf.Domain.Enums;

namespace PhotoTo3mf.Domain.Models;

public sealed class FilamentSlot
{
    public int SlotIndex { get; set; } = 1; // 1..4 (ACE Pro slot)
    public string Name { get; set; } = "Black PLA";
    public string Material { get; set; } = "PLA"; // PLA, PLA Matte, PLA Silk, PETG
    public string HexColor { get; set; } = "#1A1A1A";
    public float TransmissionDistanceMm { get; set; } = 1.5f; // HueForge TD (0.2 .. 12.0 mm)
    public float SwapHeightMm { get; set; } = 0f; // HueForge start height in mm
    public float ReliefHeightMm { get; set; } = 0.6f; // Relief mode extra height in mm
    public bool Enabled { get; set; } = true;
}

public sealed class ConversionSettings
{
    public ConversionMode Mode { get; set; } = ConversionMode.FlatMultiColor;
    public int MaxColors { get; set; } = 4; // 1..4
    public float WidthMm { get; set; } = 100f; // 20..240 mm
    public int GridResolution { get; set; } = 140; // 40..280 px along longest edge
    public float LayerHeightMm { get; set; } = 0.08f; // 0.04..0.32 mm
    public float FirstLayerHeightMm { get; set; } = 0.16f; // 0.08..0.32 mm
    public float BaseThicknessMm { get; set; } = 0.80f; // Base backing (Flat/Relief) or min floor (HueForge)
    public float ColorThicknessMm { get; set; } = 0.60f; // Color inlay thickness (Flat) or total height (HueForge)
    public int BaseFilamentSlot { get; set; } = 1; // 1..4, or 0 for no separate backing plate
    public ShapeFrame Shape { get; set; } = ShapeFrame.RoundedRectangle;
    public float CornerRadiusPercent { get; set; } = 8f; // 0..45
    public bool KeychainHole { get; set; } = false;
    public float KeychainHoleDiameterMm { get; set; } = 4.5f;
    public DitheringMode Dithering { get; set; } = DitheringMode.None;
    public HueForgeMappingMode HueForgeMapping { get; set; } = HueForgeMappingMode.Luminance;
    public bool HueForgeSingleMesh { get; set; } = false;
    public int DespecklePasses { get; set; } = 1; // 0..3
    public float Contrast { get; set; } = 0f; // -0.5..0.5
    public float Brightness { get; set; } = 0f; // -0.5..0.5
    public float Gamma { get; set; } = 1.0f; // 0.4..2.5
    public float Sharpness { get; set; } = 0.35f; // 0..2.0 (unsharp detail boost)
    public float LocalContrast { get; set; } = 0.25f; // 0..1.0 (micro-detail boost for 0.4mm nozzle)
    public float HeightSmoothing { get; set; } = 0.30f; // 0..1.0 (edge-preserving Z smoothing for clean 0.4mm paths)
    public float CropZoom { get; set; } = 1.0f; // 1.0..3.0
    public float CropOffsetX { get; set; } = 0f; // -1.0..1.0
    public float CropOffsetY { get; set; } = 0f; // -1.0..1.0
    public bool InvertHeight { get; set; } = false;
    public List<FilamentSlot> Filaments { get; set; } = [];

    public void Clamp()
    {
        MaxColors = Math.Clamp(MaxColors, 1, 4);
        WidthMm = Math.Clamp(WidthMm, 20f, 240f);
        GridResolution = Math.Clamp(GridResolution, 40, 500);
        LayerHeightMm = Math.Clamp(LayerHeightMm, 0.04f, 0.32f);
        FirstLayerHeightMm = Math.Clamp(FirstLayerHeightMm, 0.08f, 0.32f);
        BaseThicknessMm = Math.Clamp(BaseThicknessMm, 0f, 6f);
        ColorThicknessMm = Math.Clamp(ColorThicknessMm, 0.24f, 8f);
        BaseFilamentSlot = Math.Clamp(BaseFilamentSlot, 0, 4);
        CornerRadiusPercent = Math.Clamp(CornerRadiusPercent, 0f, 45f);
        KeychainHoleDiameterMm = Math.Clamp(KeychainHoleDiameterMm, 2.5f, 12f);
        DespecklePasses = Math.Clamp(DespecklePasses, 0, 3);
        Contrast = Math.Clamp(Contrast, -0.5f, 0.5f);
        Brightness = Math.Clamp(Brightness, -0.5f, 0.5f);
        Gamma = Math.Clamp(Gamma, 0.4f, 2.5f);
        Sharpness = Math.Clamp(Sharpness, 0f, 2.0f);
        LocalContrast = Math.Clamp(LocalContrast, 0f, 1.0f);
        HeightSmoothing = Math.Clamp(HeightSmoothing, 0f, 1.0f);
        CropZoom = Math.Clamp(CropZoom, 1.0f, 3.0f);
        CropOffsetX = Math.Clamp(CropOffsetX, -1.0f, 1.0f);
        CropOffsetY = Math.Clamp(CropOffsetY, -1.0f, 1.0f);
    }
}
