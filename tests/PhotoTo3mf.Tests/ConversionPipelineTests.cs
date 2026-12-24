using System.IO.Compression;
using System.Xml.Linq;
using PhotoTo3mf.Application.Services;
using PhotoTo3mf.Domain.Enums;
using PhotoTo3mf.Domain.Models;
using PhotoTo3mf.Infrastructure.Export;
using PhotoTo3mf.Infrastructure.Geometry;
using PhotoTo3mf.Infrastructure.Imaging;
using SkiaSharp;

namespace PhotoTo3mf.Tests;

public sealed class ConversionPipelineTests
{
    private readonly ImageProcessingService _imageService = new();
    private readonly MeshGeneratorService _meshService = new();
    private readonly ThreeMfExporter _exporter = new();

    private static byte[] CreateTestFourColorPng(int width = 48, int height = 48)
    {
        using var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                // 4 distinct color quadrants + a checkerboard strip in center to stress pinch-corner manifoldness!
                if (x >= 20 && x < 28 && y >= 20 && y < 28)
                {
                    bmp.SetPixel(x, y, ((x + y) % 2 == 0) ? new SKColor(20, 20, 20, 255) : new SKColor(245, 245, 245, 255));
                }
                else if (x < width / 2 && y < height / 2)
                {
                    bmp.SetPixel(x, y, new SKColor(20, 20, 24, 255)); // Dark
                }
                else if (x >= width / 2 && y < height / 2)
                {
                    bmp.SetPixel(x, y, new SKColor(220, 38, 38, 255)); // Red
                }
                else if (x < width / 2 && y >= height / 2)
                {
                    bmp.SetPixel(x, y, new SKColor(250, 204, 21, 255)); // Yellow
                }
                else
                {
                    bmp.SetPixel(x, y, new SKColor(250, 250, 250, 255)); // White
                }
            }
        }

        using SKImage img = SKImage.FromBitmap(bmp);
        using SKData data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static byte[] CreateTestJpeg(int width = 80, int height = 60)
    {
        using var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                bmp.SetPixel(x, y, new SKColor((byte)(x * 3), (byte)(y * 4), 140, 255));

        using SKImage img = SKImage.FromBitmap(bmp);
        using SKData data = img.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    [Fact]
    public void ProcessImage_RealOpaqueJpeg_SucceedsAndGeneratesWatertightMeshes()
    {
        byte[] jpg = CreateTestJpeg();
        var settings = new ConversionSettings { Mode = ConversionMode.FlatMultiColor, MaxColors = 4, GridResolution = 40 };
        var pipeline = new PhotoTo3mfPipeline(_imageService, _meshService, _exporter);

        var analyze = pipeline.AnalyzeImage(jpg, 4);
        Assert.True(analyze.IsSuccess, analyze.Error);

        var preview = pipeline.GeneratePreview(jpg, settings);
        Assert.True(preview.IsSuccess, preview.Error);
        Assert.NotNull(preview.Value);
        Assert.True(preview.Value!.AllPartsWatertight);
    }

    [Fact]
    public void ExportThreeMf_SubsetPetgSlots2And3_PreservesExactAceProExtruderSlots()
    {
        byte[] png = CreateTestFourColorPng(40, 40);
        var settings = new ConversionSettings
        {
            Mode = ConversionMode.FlatMultiColor,
            MaxColors = 2,
            GridResolution = 32,
            Filaments =
            [
                new() { SlotIndex = 1, Name = "Smėlio", Material = "PLA", HexColor = "#C5AA88", Enabled = false },
                new() { SlotIndex = 2, Name = "Juoda", Material = "PETG", HexColor = "#1A1E1B", Enabled = true },
                new() { SlotIndex = 3, Name = "Raudona", Material = "PETG", HexColor = "#B51D31", Enabled = true },
                new() { SlotIndex = 4, Name = "Mėlyna", Material = "PLA", HexColor = "#5A6494", Enabled = false }
            ]
        };

        var pipeline = new PhotoTo3mfPipeline(_imageService, _meshService, _exporter);
        var export = pipeline.ExportThreeMf(png, "petg_2color.png", settings);
        Assert.True(export.IsSuccess, export.Error);

        using var zip = new ZipArchive(new MemoryStream(export.Value!.Content), ZipArchiveMode.Read);
        using var cfgReader = new StreamReader(zip.GetEntry("Metadata/model_settings.config")!.Open());
        string cfgXml = cfgReader.ReadToEnd();
        Assert.Contains("value=\"2\"", cfgXml);
        Assert.Contains("value=\"3\"", cfgXml);
        Assert.DoesNotContain("key=\"extruder\" value=\"1\"", cfgXml);
        Assert.DoesNotContain("key=\"extruder\" value=\"4\"", cfgXml);

        using var modelReader = new StreamReader(zip.GetEntry("3D/3dmodel.model")!.Open());
        string modelXml = modelReader.ReadToEnd();
        Assert.Contains("[PETG]", modelXml);
        Assert.Contains("BambuStudio:3mfVersion", modelXml);
        Assert.Contains("<plate>", cfgXml);
    }

    [Fact]
    public void ExportThreeMf_HueForgeSingleMesh_IncludesCustomGcodePerLayerSwaps()
    {
        byte[] png = CreateTestFourColorPng(40, 40);
        var settings = new ConversionSettings
        {
            Mode = ConversionMode.HueForgeLayered,
            HueForgeSingleMesh = true,
            MaxColors = 4,
            GridResolution = 32,
            LayerHeightMm = 0.08f,
            FirstLayerHeightMm = 0.16f,
            BaseThicknessMm = 0.48f,
            ColorThicknessMm = 2.24f
        };

        var pipeline = new PhotoTo3mfPipeline(_imageService, _meshService, _exporter);
        var export = pipeline.ExportThreeMf(png, "hueforge_single.png", settings);
        Assert.True(export.IsSuccess, export.Error);

        using var zip = new ZipArchive(new MemoryStream(export.Value!.Content), ZipArchiveMode.Read);
        ZipArchiveEntry? layerEntry = zip.GetEntry("Metadata/custom_gcode_per_layer.xml");
        Assert.NotNull(layerEntry);
        using var r = new StreamReader(layerEntry!.Open());
        string xml = r.ReadToEnd();
        Assert.Contains("gcode=\"tool_change\"", xml);
        Assert.Contains("extruder=\"2\"", xml);
    }

    [Fact]
    public void ThreeMfRemapper_InspectAndRemapSingleMeshHueForge_PaintsZLayersAndUpdatesExtruders()
    {
        byte[] png = CreateTestFourColorPng(36, 36);
        var settings = new ConversionSettings
        {
            Mode = ConversionMode.HueForgeLayered,
            HueForgeSingleMesh = true,
            MaxColors = 2,
            GridResolution = 28,
            LayerHeightMm = 0.08f,
            FirstLayerHeightMm = 0.16f,
            BaseThicknessMm = 0.48f,
            ColorThicknessMm = 1.44f
        };

        var pipeline = new PhotoTo3mfPipeline(_imageService, _meshService, _exporter);
        var export = pipeline.ExportThreeMf(png, "source_hueforge.png", settings);
        Assert.True(export.IsSuccess);

        var remapper = new ThreeMfRemapperService();
        var inspect = remapper.Inspect(export.Value!.Content, "source_hueforge.3mf");
        Assert.True(inspect.IsSuccess, inspect.Error);
        Assert.True(inspect.Value!.HasLayerSwaps);
        Assert.Equal(2, inspect.Value.Slots.Count);
        Assert.NotEmpty(inspect.Value.PreviewParts);

        // Remap Slot 1 -> ACE Pro Slot 2 (PETG Black) and Slot 2 -> ACE Pro Slot 3 (PETG Red) + paint Z-layers!
        var remapReq = new ThreeMfRemapRequest
        {
            PaintZLayersOntoMesh = true,
            SlotMappings =
            [
                new() { SourceSlot = 1, TargetSlot = 2, TargetHexColor = "#111317", TargetMaterial = "PETG", TargetName = "PETG Juoda" },
                new() { SourceSlot = 2, TargetSlot = 3, TargetHexColor = "#DC2626", TargetMaterial = "PETG", TargetName = "PETG Raudona" }
            ]
        };

        var remapped = remapper.ApplyRemap(export.Value.Content, "source_hueforge.3mf", remapReq);
        Assert.True(remapped.IsSuccess, remapped.Error);

        using var zip = new ZipArchive(new MemoryStream(remapped.Value!.Content), ZipArchiveMode.Read);
        using var cfgR = new StreamReader(zip.GetEntry("Metadata/model_settings.config")!.Open());
        string cfg = cfgR.ReadToEnd();
        Assert.Contains("key=\"extruder\" value=\"2\"", cfg);

        using var layerR = new StreamReader(zip.GetEntry("Metadata/custom_gcode_per_layer.xml")!.Open());
        string layerXml = layerR.ReadToEnd();
        Assert.Contains("extruder=\"3\"", layerXml);
        Assert.Contains("color=\"#DC2626\"", layerXml);

        using var modelR = new StreamReader(zip.GetEntry("3D/3dmodel.model")!.Open());
        string modelXml = modelR.ReadToEnd();
        // Extruder 3 paint_color leaf encoding is "0C"!
        Assert.Contains("paint_color=\"0C\"", modelXml);
    }

    [Fact]
    public void BookmarkShape_AutoCropsTo1By3RatioAndGeneratesWatertight50x150Mesh()
    {
        byte[] png = CreateTestFourColorPng(120, 120);
        var settings = new ConversionSettings
        {
            Mode = ConversionMode.HueForgeLayered,
            Shape = ShapeFrame.Bookmark,
            WidthMm = 50f,
            GridResolution = 90,
            BaseThicknessMm = 0.40f,
            ColorThicknessMm = 1.28f,
            LayerHeightMm = 0.08f,
            FirstLayerHeightMm = 0.16f,
            KeychainHole = true,
            CropZoom = 1.2f,
            CropOffsetX = 0.1f,
            CropOffsetY = -0.1f,
            MaxColors = 2
        };

        var pipeline = new PhotoTo3mfPipeline(_imageService, _meshService, _exporter);
        var preview = pipeline.GeneratePreview(png, settings);
        Assert.True(preview.IsSuccess, preview.Error);
        Assert.Equal(50f, preview.Value!.WidthMm, precision: 0);
        Assert.InRange(preview.Value.HeightMm, 145f, 155f);
        Assert.True(preview.Value.AllPartsWatertight);
    }

    [Theory]
    [InlineData(ShapeFrame.ChristmasOrnament)]
    [InlineData(ShapeFrame.OrnamentStar)]
    [InlineData(ShapeFrame.OrnamentTree)]
    [InlineData(ShapeFrame.OrnamentHeart)]
    [InlineData(ShapeFrame.OrnamentBell)]
    [InlineData(ShapeFrame.OrnamentSnowflake)]
    public void AllChristmasOrnamentShapes_GenerateWatertightMeshes(ShapeFrame shape)
    {
        byte[] png = CreateTestFourColorPng(120, 120);
        var settings = new ConversionSettings
        {
            Mode = ConversionMode.HueForgeLayered,
            Shape = shape,
            WidthMm = 85f,
            GridResolution = 90,
            BaseThicknessMm = 0.56f,
            ColorThicknessMm = 1.92f,
            LayerHeightMm = 0.08f,
            FirstLayerHeightMm = 0.16f,
            MaxColors = 2
        };

        var pipeline = new PhotoTo3mfPipeline(_imageService, _meshService, _exporter);
        var preview = pipeline.GeneratePreview(png, settings);
        Assert.True(preview.IsSuccess, preview.Error);
        Assert.Equal(85f, preview.Value!.WidthMm, precision: 0);
        Assert.InRange(preview.Value.HeightMm, 98f, 110f);
        Assert.True(preview.Value.AllPartsWatertight);
    }

    [Fact]
    public void ExtractOptimalPalette_ExtractsUpToFourDistinctColorsSortedDarkToLight()
    {
        byte[] png = CreateTestFourColorPng();

        List<FilamentSlot> palette = _imageService.ExtractOptimalPalette(png, 4);

        Assert.Equal(4, palette.Count);
        for (int i = 1; i < palette.Count; i++)
        {
            float prevLum = RgbColor.FromHex(palette[i - 1].HexColor).RelativeLuminance();
            float currLum = RgbColor.FromHex(palette[i].HexColor).RelativeLuminance();
            Assert.True(prevLum <= currLum + 0.01f, "Palette should be sorted darkest to lightest.");
        }
    }

    [Fact]
    public void WatertightGridMeshBuilder_CheckerboardPinchCorners_RemainsStrictly2Manifold()
    {
        const int size = 10;
        var mask = new bool[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                mask[y * size + x] = (x + y) % 2 == 0;

        TriangleMesh mesh = WatertightGridMeshBuilder.BuildLayerMesh(
            size, size, 1.0f, mask, 0f, (_, _) => 1.0f, 1, "Checkerboard", "#111111");

        ManifoldCheckResult check = mesh.VerifyManifold();
        Assert.True(check.IsWatertight, $"Boundary={check.BoundaryEdges}, NonManifold={check.NonManifoldEdges}, Degenerate={check.DegenerateTriangles}");
        Assert.Equal(0, check.BoundaryEdges);
        Assert.Equal(0, check.NonManifoldEdges);
        Assert.Equal(0, check.DegenerateTriangles);
        Assert.True(check.SignedVolumeMm3 > 49.0);
    }

    [Theory]
    [InlineData(ConversionMode.FlatMultiColor, ShapeFrame.RoundedRectangle, true)]
    [InlineData(ConversionMode.ReliefMultiColor, ShapeFrame.Circle, false)]
    [InlineData(ConversionMode.HueForgeLayered, ShapeFrame.Rectangle, false)]
    public void EndToEndPipeline_GeneratesWatertightPartsAndValidThreeMfArchive(
        ConversionMode mode, ShapeFrame shape, bool keychainHole)
    {
        byte[] png = CreateTestFourColorPng(60, 60);
        var settings = new ConversionSettings
        {
            Mode = mode,
            MaxColors = 4,
            WidthMm = 80f,
            GridResolution = 48,
            LayerHeightMm = mode == ConversionMode.HueForgeLayered ? 0.08f : 0.20f,
            FirstLayerHeightMm = mode == ConversionMode.HueForgeLayered ? 0.16f : 0.20f,
            BaseThicknessMm = mode == ConversionMode.HueForgeLayered ? 0.48f : 0.80f,
            ColorThicknessMm = mode == ConversionMode.HueForgeLayered ? 2.24f : 0.60f,
            Shape = shape,
            KeychainHole = keychainHole,
            DespecklePasses = 0 // Preserve checkerboard stress test
        };

        ProcessedImageData processed = _imageService.ProcessImage(png, settings);
        List<TriangleMesh> parts = _meshService.GenerateMeshes(processed, settings);

        Assert.NotEmpty(parts);
        foreach (TriangleMesh part in parts)
        {
            ManifoldCheckResult check = part.VerifyManifold();
            Assert.True(check.IsWatertight,
                $"Part {part.Name} failed manifold check: boundary={check.BoundaryEdges}, nonManifold={check.NonManifoldEdges}, deg={check.DegenerateTriangles}, vol={check.SignedVolumeMm3}");
        }

        var pipeline = new PhotoTo3mfPipeline(_imageService, _meshService, _exporter);
        var exportResult = pipeline.ExportThreeMf(png, "test_photo.png", settings);
        Assert.True(exportResult.IsSuccess, exportResult.Error);
        Assert.NotNull(exportResult.Value);

        // Validate 3MF ZIP structure and UTF-8 XML declarations
        using var zip = new ZipArchive(new MemoryStream(exportResult.Value!.Content), ZipArchiveMode.Read);
        Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        Assert.NotNull(zip.GetEntry("_rels/.rels"));
        Assert.NotNull(zip.GetEntry("3D/3dmodel.model"));
        Assert.NotNull(zip.GetEntry("Metadata/model_settings.config"));
        Assert.NotNull(zip.GetEntry("Metadata/thumbnail.png"));

        using var modelStream = zip.GetEntry("3D/3dmodel.model")!.Open();
        using var reader = new StreamReader(modelStream);
        string modelXml = reader.ReadToEnd();
        Assert.Contains("encoding=\"utf-8\"", modelXml);

        XDocument doc = XDocument.Parse(modelXml);
        XNamespace ns = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
        var baseMaterials = doc.Descendants(ns + "base").ToList();
        Assert.Equal(4, baseMaterials.Count);
        var components = doc.Descendants(ns + "component").ToList();
        Assert.Equal(parts.Count, components.Count);
    }
}
