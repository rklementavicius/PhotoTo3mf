using PhotoTo3mf.Application.Interfaces;
using PhotoTo3mf.Domain.Enums;
using PhotoTo3mf.Domain.Models;
using SkiaSharp;

namespace PhotoTo3mf.Infrastructure.Imaging;

public sealed class ImageProcessingService : IImageProcessingService
{
    private static readonly float[,] Bayer4x4 =
    {
        {  0f / 16f,  8f / 16f,  2f / 16f, 10f / 16f },
        { 12f / 16f,  4f / 16f, 14f / 16f,  6f / 16f },
        {  3f / 16f, 11f / 16f,  1f / 16f,  9f / 16f },
        { 15f / 16f,  7f / 16f, 13f / 16f,  5f / 16f }
    };

    public List<FilamentSlot> ExtractOptimalPalette(byte[] imageBytes, int maxColors)
    {
        using SKBitmap decoded = DecodeAutoOriented(imageBytes);

        // Downscale for fast palette sampling
        const int sampleMax = 160;
        SKBitmap sampleBmp = decoded;
        SKBitmap? resized = null;
        try
        {
            if (decoded.Width > sampleMax || decoded.Height > sampleMax)
            {
                double scale = sampleMax / (double)Math.Max(decoded.Width, decoded.Height);
                int w = Math.Max(1, (int)Math.Round(decoded.Width * scale));
                int h = Math.Max(1, (int)Math.Round(decoded.Height * scale));
                resized = decoded.Resize(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul), SKSamplingOptions.Default);
                sampleBmp = resized ?? decoded;
            }

            var samples = new List<RgbColor>(sampleBmp.Width * sampleBmp.Height);
            for (int y = 0; y < sampleBmp.Height; y++)
            {
                for (int x = 0; x < sampleBmp.Width; x++)
                {
                    SKColor c = sampleBmp.GetPixel(x, y);
                    if (c.Alpha >= 128)
                        samples.Add(new RgbColor(c.Red, c.Green, c.Blue));
                }
            }

            return KMeansPaletteExtractor.Extract(samples, maxColors);
        }
        finally
        {
            resized?.Dispose();
        }
    }

    public ProcessedImageData ProcessImage(byte[] imageBytes, ConversionSettings settings)
    {
        settings.Clamp();

        using SKBitmap decoded = DecodeAutoOriented(imageBytes);
        using SKBitmap? cropped = ApplyCropAndAspect(decoded, settings);
        SKBitmap source = cropped ?? decoded;

        int srcW = source.Width;
        int srcH = source.Height;
        int maxEdge = Math.Max(srcW, srcH);
        double scale = settings.GridResolution / (double)maxEdge;
        int gridW = Math.Max(8, (int)Math.Round(srcW * scale));
        int gridH = Math.Max(8, (int)Math.Round(srcH * scale));

        using SKBitmap resized = source.Resize(
            new SKImageInfo(gridW, gridH, SKColorType.Rgba8888, SKAlphaType.Unpremul),
            new SKSamplingOptions(SKCubicResampler.CatmullRom))
            ?? throw new InvalidOperationException("Failed to resize image.");

        float pixelSizeMm = settings.WidthMm / gridW;
        float widthMm = gridW * pixelSizeMm;
        float heightMm = gridH * pixelSizeMm;

        int totalCells = gridW * gridH;
        var pixels = new RgbColor[totalCells];
        var alphaMask = new bool[totalCells];

        for (int y = 0; y < gridH; y++)
        {
            for (int x = 0; x < gridW; x++)
            {
                SKColor p = resized.GetPixel(x, y);
                int idx = y * gridW + x;
                alphaMask[idx] = p.Alpha >= 128;
                pixels[idx] = AdjustColor(new RgbColor(p.Red, p.Green, p.Blue), settings.Brightness, settings.Contrast, settings.Gamma);
            }
        }

        if (settings.LocalContrast > 0.01f)
        {
            ApplyLocalContrast(pixels, gridW, gridH, settings.LocalContrast);
        }

        if (settings.Sharpness > 0.01f)
        {
            ApplyUnsharpMask(pixels, gridW, gridH, settings.Sharpness);
        }

        // Build geometric shape mask (Rectangle / RoundedRectangle / Circle / Silhouette + optional KeychainHole)
        bool[] activeMask = BuildShapeMask(gridW, gridH, widthMm, heightMm, pixelSizeMm, alphaMask, settings);

        // Resolve 1..4 enabled filaments
        List<FilamentSlot> filaments = ResolveFilaments(pixels, activeMask, settings);

        var colorIndices = new int[totalCells];
        Array.Fill(colorIndices, -1);
        var heightMapMm = new float[totalCells];
        var simulatedPixels = new RgbColor[totalCells];
        List<SwapInstruction> swapSchedule;
        float totalHeightMm;
        int totalLayers;

        if (settings.Mode == ConversionMode.HueForgeLayered)
        {
            ProcessHueForge(
                gridW, gridH, pixels, activeMask, filaments, settings,
                colorIndices, heightMapMm, simulatedPixels,
                out swapSchedule, out totalHeightMm, out totalLayers);
        }
        else
        {
            ProcessFlatOrRelief(
                gridW, gridH, pixels, activeMask, filaments, settings,
                colorIndices, heightMapMm, simulatedPixels,
                out swapSchedule, out totalHeightMm, out totalLayers);
        }

        byte[] previewPng = EncodePreviewPng(gridW, gridH, activeMask, simulatedPixels, targetMaxEdge: 560);
        byte[] thumbPng = EncodePreviewPng(gridW, gridH, activeMask, simulatedPixels, targetMaxEdge: 256);

        return new ProcessedImageData
        {
            GridWidth = gridW,
            GridHeight = gridH,
            WidthMm = MathF.Round(widthMm, 2),
            HeightMm = MathF.Round(heightMm, 2),
            PixelSizeMm = pixelSizeMm,
            ActiveMask = activeMask,
            ColorIndices = colorIndices,
            HeightMapMm = heightMapMm,
            SimulatedPixels = simulatedPixels,
            SimulatedPreviewPng = previewPng,
            ThumbnailPng = thumbPng,
            ResolvedFilaments = filaments,
            SwapSchedule = swapSchedule,
            TotalHeightMm = MathF.Round(totalHeightMm, 3),
            TotalLayers = totalLayers
        };
    }

    private static List<FilamentSlot> ResolveFilaments(RgbColor[] pixels, bool[] activeMask, ConversionSettings settings)
    {
        var enabled = settings.Filaments
            .Where(f => f.Enabled)
            .OrderBy(f => f.SlotIndex)
            .Take(settings.MaxColors)
            .Select((f, idx) => new FilamentSlot
            {
                SlotIndex = f.SlotIndex is >= 1 and <= 4 ? f.SlotIndex : idx + 1,
                Name = string.IsNullOrWhiteSpace(f.Name) ? $"Spalva {idx + 1}" : f.Name.Trim(),
                Material = string.IsNullOrWhiteSpace(f.Material) ? "PLA" : f.Material.Trim(),
                HexColor = RgbColor.FromHex(f.HexColor, new RgbColor(128, 128, 128)).ToHex(),
                TransmissionDistanceMm = Math.Clamp(f.TransmissionDistanceMm, 0.15f, 15f),
                SwapHeightMm = Math.Clamp(f.SwapHeightMm, 0f, 10f),
                ReliefHeightMm = Math.Clamp(f.ReliefHeightMm, 0.16f, 4f),
                Enabled = true
            })
            .ToList();

        if (enabled.Count > 0)
            return enabled;

        var activePixels = new List<RgbColor>(pixels.Length);
        for (int i = 0; i < pixels.Length; i++)
        {
            if (activeMask[i])
                activePixels.Add(pixels[i]);
        }

        return KMeansPaletteExtractor.Extract(activePixels, settings.MaxColors);
    }

    private static void ProcessFlatOrRelief(
        int gridW,
        int gridH,
        RgbColor[] pixels,
        bool[] activeMask,
        List<FilamentSlot> filaments,
        ConversionSettings settings,
        int[] colorIndices,
        float[] heightMapMm,
        RgbColor[] simulatedPixels,
        out List<SwapInstruction> swapSchedule,
        out float totalHeightMm,
        out int totalLayers)
    {
        int k = filaments.Count;
        var palRgb = filaments.Select(f => RgbColor.FromHex(f.HexColor)).ToArray();
        var palLab = palRgb.Select(CieLabColor.FromRgb).ToArray();

        if (settings.Dithering == DitheringMode.FloydSteinberg)
        {
            var bufR = new float[pixels.Length];
            var bufG = new float[pixels.Length];
            var bufB = new float[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                bufR[i] = pixels[i].R;
                bufG[i] = pixels[i].G;
                bufB[i] = pixels[i].B;
            }

            for (int y = 0; y < gridH; y++)
            {
                for (int x = 0; x < gridW; x++)
                {
                    int idx = y * gridW + x;
                    if (!activeMask[idx]) continue;

                    var cur = new RgbColor(
                        (byte)Math.Clamp(MathF.Round(bufR[idx]), 0, 255),
                        (byte)Math.Clamp(MathF.Round(bufG[idx]), 0, 255),
                        (byte)Math.Clamp(MathF.Round(bufB[idx]), 0, 255));

                    int best = FindNearestPaletteIndex(cur, palLab);
                    colorIndices[idx] = best;

                    float errR = bufR[idx] - palRgb[best].R;
                    float errG = bufG[idx] - palRgb[best].G;
                    float errB = bufB[idx] - palRgb[best].B;

                    DistributeError(bufR, bufG, bufB, activeMask, gridW, gridH, x + 1, y, errR, errG, errB, 7f / 16f);
                    DistributeError(bufR, bufG, bufB, activeMask, gridW, gridH, x - 1, y + 1, errR, errG, errB, 3f / 16f);
                    DistributeError(bufR, bufG, bufB, activeMask, gridW, gridH, x, y + 1, errR, errG, errB, 5f / 16f);
                    DistributeError(bufR, bufG, bufB, activeMask, gridW, gridH, x + 1, y + 1, errR, errG, errB, 1f / 16f);
                }
            }
        }
        else if (settings.Dithering == DitheringMode.OrderedBayer)
        {
            const float spread = 42f;
            for (int y = 0; y < gridH; y++)
            {
                for (int x = 0; x < gridW; x++)
                {
                    int idx = y * gridW + x;
                    if (!activeMask[idx]) continue;

                    float threshold = (Bayer4x4[y & 3, x & 3] - 0.5f) * spread;
                    var dithered = new RgbColor(
                        (byte)Math.Clamp(MathF.Round(pixels[idx].R + threshold), 0, 255),
                        (byte)Math.Clamp(MathF.Round(pixels[idx].G + threshold), 0, 255),
                        (byte)Math.Clamp(MathF.Round(pixels[idx].B + threshold), 0, 255));

                    colorIndices[idx] = FindNearestPaletteIndex(dithered, palLab);
                }
            }
        }
        else
        {
            for (int i = 0; i < pixels.Length; i++)
            {
                if (!activeMask[i]) continue;
                colorIndices[i] = FindNearestPaletteIndex(pixels[i], palLab);
            }

            // Clean unprintable single-pixel noise islands
            for (int pass = 0; pass < settings.DespecklePasses; pass++)
            {
                DespecklePass(colorIndices, activeMask, gridW, gridH, k);
            }
        }

        float baseH = settings.BaseFilamentSlot > 0 ? settings.BaseThicknessMm : 0f;
        float maxH = baseH;
        var counts = new int[k];
        int activeTotal = 0;

        for (int i = 0; i < pixels.Length; i++)
        {
            if (!activeMask[i] || colorIndices[i] < 0) continue;
            activeTotal++;
            int ci = colorIndices[i];
            counts[ci]++;
            simulatedPixels[i] = palRgb[ci];

            float partTop = settings.Mode == ConversionMode.ReliefMultiColor
                ? baseH + filaments[ci].ReliefHeightMm
                : baseH + settings.ColorThicknessMm;

            heightMapMm[i] = partTop;
            if (partTop > maxH) maxH = partTop;
        }

        totalHeightMm = MathF.Max(0.4f, maxH);
        totalLayers = HueForgeOpticalSimulator.HeightToLayerNumber(totalHeightMm, settings.FirstLayerHeightMm, settings.LayerHeightMm);

        swapSchedule = new List<SwapInstruction>(k);
        int effectiveBaseSlot = settings.BaseFilamentSlot > 0
            ? (filaments.Any(f => f.SlotIndex == settings.BaseFilamentSlot) ? settings.BaseFilamentSlot : filaments[0].SlotIndex)
            : 0;

        for (int i = 0; i < k; i++)
        {
            float startZ = (effectiveBaseSlot == filaments[i].SlotIndex) ? 0f : baseH;
            float endZ = settings.Mode == ConversionMode.ReliefMultiColor
                ? baseH + filaments[i].ReliefHeightMm
                : baseH + settings.ColorThicknessMm;
            float pct = activeTotal > 0 ? MathF.Round(counts[i] * 100f / activeTotal, 1) : 0f;

            swapSchedule.Add(new SwapInstruction(
                filaments[i].SlotIndex,
                filaments[i].Name,
                filaments[i].Material,
                filaments[i].HexColor,
                HueForgeOpticalSimulator.HeightToLayerNumber(startZ, settings.FirstLayerHeightMm, settings.LayerHeightMm),
                MathF.Round(startZ, 2),
                MathF.Round(endZ, 2),
                pct));
        }
    }

    private static void ProcessHueForge(
        int gridW,
        int gridH,
        RgbColor[] pixels,
        bool[] activeMask,
        List<FilamentSlot> filaments,
        ConversionSettings settings,
        int[] colorIndices,
        float[] heightMapMm,
        RgbColor[] simulatedPixels,
        out List<SwapInstruction> swapSchedule,
        out float totalHeightMm,
        out int totalLayers)
    {
        float minFloorMm = MathF.Max(settings.FirstLayerHeightMm, settings.BaseThicknessMm);
        float maxTotalMm = MathF.Max(minFloorMm + settings.LayerHeightMm * Math.Max(2, filaments.Count), settings.ColorThicknessMm);

        List<HueForgeBand> bands = HueForgeOpticalSimulator.ResolveBands(
            filaments, minFloorMm, maxTotalMm, settings.FirstLayerHeightMm, settings.LayerHeightMm);

        // Reflect resolved swap heights back into ResolvedFilaments so the UI sliders display exact values
        for (int i = 0; i < bands.Count; i++)
        {
            filaments[i].SwapHeightMm = MathF.Round(bands[i].StartHeightMm, 2);
        }

        List<HueForgeLayerEntry> lut = HueForgeOpticalSimulator.BuildLayerLut(
            bands, minFloorMm, maxTotalMm, settings.FirstLayerHeightMm, settings.LayerHeightMm);

        var bandCounts = new int[bands.Count];
        int activeTotal = 0;

        for (int i = 0; i < pixels.Length; i++)
        {
            if (!activeMask[i]) continue;
            activeTotal++;

            HueForgeLayerEntry entry;
            if (settings.HueForgeMapping == HueForgeMappingMode.ColorAware)
            {
                CieLabColor lab = CieLabColor.FromRgb(pixels[i]);
                int bestIdx = 0;
                float bestDist = float.MaxValue;
                for (int l = 0; l < lut.Count; l++)
                {
                    float d = CieLabColor.DeltaESquared(lab, lut[l].SimulatedLab);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestIdx = l;
                    }
                }
                entry = lut[bestIdx];
            }
            else
            {
                // Perceptual luminance (CIE L* / 100) for ultra-smooth tonal gradation
                float lum = Math.Clamp(CieLabColor.FromRgb(pixels[i]).L / 100f, 0f, 1f);
                if (settings.InvertHeight)
                    lum = 1f - lum;

                int lutIdx = Math.Clamp((int)MathF.Round(lum * (lut.Count - 1)), 0, lut.Count - 1);
                entry = lut[lutIdx];
            }

            heightMapMm[i] = entry.HeightMm;
            simulatedPixels[i] = entry.SimulatedRgb;

            // Track highest band reached for this cell
            int topBand = 0;
            for (int b = 0; b < bands.Count; b++)
            {
                if (entry.HeightMm > bands[b].StartHeightMm + 1e-4f)
                    topBand = b;
            }
            colorIndices[i] = topBand;

            // Every band below or equal to topBand has material at this pixel
            for (int b = 0; b <= topBand; b++)
            {
                bandCounts[b]++;
            }
        }

        // Edge-preserving bilateral height smoothing removes single-pixel nozzle jitter spikes while keeping crisp edges!
        if (settings.HeightSmoothing > 0.01f && lut.Count > 1)
        {
            ApplyEdgePreservingHeightSmoothing(
                gridW, gridH, activeMask, heightMapMm,
                settings.HeightSmoothing,
                settings.FirstLayerHeightMm,
                settings.LayerHeightMm,
                lut);

            // Refresh simulated preview & band coverage after smoothing
            Array.Clear(bandCounts);
            for (int i = 0; i < pixels.Length; i++)
            {
                if (!activeMask[i]) continue;
                float h = heightMapMm[i];
                HueForgeLayerEntry nearest = lut[0];
                float bestDiff = MathF.Abs(h - lut[0].HeightMm);
                for (int l = 1; l < lut.Count; l++)
                {
                    float d = MathF.Abs(h - lut[l].HeightMm);
                    if (d < bestDiff)
                    {
                        bestDiff = d;
                        nearest = lut[l];
                    }
                }
                simulatedPixels[i] = nearest.SimulatedRgb;
                int topBand = 0;
                for (int b = 0; b < bands.Count; b++)
                {
                    if (h > bands[b].StartHeightMm + 1e-4f)
                        topBand = b;
                }
                colorIndices[i] = topBand;
                for (int b = 0; b <= topBand; b++)
                    bandCounts[b]++;
            }
        }

        totalHeightMm = bands.Count > 0 ? bands[^1].EndHeightMm : maxTotalMm;
        totalLayers = lut.Count > 0 ? lut[^1].LayerNumber : 1;

        swapSchedule = new List<SwapInstruction>(bands.Count);
        for (int b = 0; b < bands.Count; b++)
        {
            float pct = activeTotal > 0 ? MathF.Round(bandCounts[b] * 100f / activeTotal, 1) : 0f;
            swapSchedule.Add(new SwapInstruction(
                bands[b].Filament.SlotIndex,
                bands[b].Filament.Name,
                bands[b].Filament.Material,
                bands[b].Filament.HexColor,
                bands[b].StartLayer,
                MathF.Round(bands[b].StartHeightMm, 2),
                MathF.Round(bands[b].EndHeightMm, 2),
                pct));
        }
    }

    private static bool[] BuildShapeMask(
        int gridW,
        int gridH,
        float widthMm,
        float heightMm,
        float pixelSizeMm,
        bool[] alphaMask,
        ConversionSettings settings)
    {
        var mask = new bool[gridW * gridH];
        float cx = widthMm * 0.5f;
        float cy = heightMm * 0.5f;
        float minDim = MathF.Min(widthMm, heightMm);
        float radius = minDim * 0.5f;
        float cornerR = minDim * (settings.CornerRadiusPercent / 100f);

        // Keychain / bookmark tassel hole placed cleanly near top-center (with safe wall margin >= 2.5mm)
        float holeR = settings.KeychainHoleDiameterMm * 0.5f;
        float holeCx = cx;
        float holeCy = settings.Shape == ShapeFrame.Bookmark
            ? holeR + 4.5f
            : MathF.Min(heightMm * 0.16f, holeR + 3.2f);
        if (settings.Shape == ShapeFrame.Circle)
        {
            // Keep inside circle top rim
            holeCy = cy - radius + holeR + 3.2f;
        }

        float bookmarkCornerR = MathF.Min(widthMm * 0.14f, 8f);

        bool isOrnamentShape = IsOrnamentShape(settings.Shape);

        for (int y = 0; y < gridH; y++)
        {
            float py = (y + 0.5f) * pixelSizeMm;
            for (int x = 0; x < gridW; x++)
            {
                float px = (x + 0.5f) * pixelSizeMm;
                int idx = y * gridW + x;

                bool inside = settings.Shape switch
                {
                    ShapeFrame.Rectangle => true,
                    ShapeFrame.Silhouette => alphaMask[idx],
                    ShapeFrame.Circle => ((px - cx) * (px - cx) + (py - cy) * (py - cy)) <= radius * radius,
                    ShapeFrame.RoundedRectangle => IsInsideRoundedRect(px, py, widthMm, heightMm, cornerR),
                    ShapeFrame.Bookmark => IsInsideRoundedRect(px, py, widthMm, heightMm, bookmarkCornerR),
                    ShapeFrame.ChristmasOrnament => IsInsideChristmasOrnament(px, py, widthMm, heightMm),
                    ShapeFrame.OrnamentStar => IsInsideOrnamentStar(px, py, widthMm, heightMm),
                    ShapeFrame.OrnamentTree => IsInsideOrnamentTree(px, py, widthMm, heightMm),
                    ShapeFrame.OrnamentHeart => IsInsideOrnamentHeart(px, py, widthMm, heightMm),
                    ShapeFrame.OrnamentBell => IsInsideOrnamentBell(px, py, widthMm, heightMm),
                    ShapeFrame.OrnamentSnowflake => IsInsideOrnamentSnowflake(px, py, widthMm, heightMm),
                    _ => true
                };

                if (inside && settings.KeychainHole && !isOrnamentShape)
                {
                    float dx = px - holeCx;
                    float dy = py - holeCy;
                    if (dx * dx + dy * dy <= holeR * holeR)
                    {
                        inside = false;
                    }
                }

                mask[idx] = inside;
            }
        }

        return mask;
    }

    private static bool IsOrnamentShape(ShapeFrame shape) => shape is
        ShapeFrame.ChristmasOrnament or
        ShapeFrame.OrnamentStar or
        ShapeFrame.OrnamentTree or
        ShapeFrame.OrnamentHeart or
        ShapeFrame.OrnamentBell or
        ShapeFrame.OrnamentSnowflake;

    private static bool IsInsideHangingLoop(float x, float y, float cx, float loopCy, float w)
    {
        float loopOuterR = w * 0.095f;
        float loopInnerR = MathF.Max(2.2f, w * 0.044f);
        float dx = x - cx;
        float dy = y - loopCy;
        float distSq = dx * dx + dy * dy;
        return distSq <= loopOuterR * loopOuterR && distSq >= loopInnerR * loopInnerR;
    }

    private static bool IsInsideChristmasOrnament(float x, float y, float w, float h)
    {
        float cx = w * 0.5f;
        float ballR = w * 0.5f;
        float ballCy = h - ballR;

        float bdx = x - cx;
        float bdy = y - ballCy;
        if (bdx * bdx + bdy * bdy <= ballR * ballR)
            return true;

        float capHalfW = w * 0.135f;
        float capTop = ballCy - ballR - w * 0.085f;
        float capBottom = ballCy - ballR + w * 0.06f;
        if (MathF.Abs(x - cx) <= capHalfW && y >= capTop && y <= capBottom)
            return true;

        float loopOuterR = w * 0.095f;
        float loopCy = MathF.Max(loopOuterR + 0.4f, capTop - loopOuterR * 0.25f);
        return IsInsideHangingLoop(x, y, cx, loopCy, w);
    }

    private static bool IsInsideOrnamentStar(float x, float y, float w, float h)
    {
        float cx = w * 0.5f;
        float bodyTop = h - w;
        float starCy = bodyTop + w * 0.53f;
        float rOuter = w * 0.49f;
        float rInner = w * 0.25f;

        // Top hanging loop anchored seamlessly at the top star tip
        float tipY = starCy - rOuter;
        float loopOuterR = w * 0.095f;
        float loopCy = MathF.Max(loopOuterR + 0.4f, tipY - loopOuterR * 0.35f);
        if (IsInsideHangingLoop(x, y, cx, loopCy, w))
            return true;

        // Small collar bridging top tip into hanging loop
        if (MathF.Abs(x - cx) <= w * 0.06f && y >= loopCy + w * 0.04f && y <= tipY + w * 0.08f)
            return true;

        // Exact 5-pointed star polygon test (10 alternating outer/inner vertices)
        float dx = x - cx;
        float dy = y - starCy;
        if (dx * dx + dy * dy > rOuter * rOuter)
            return false;

        bool inside = false;
        const int n = 10;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            float ai = -MathF.PI * 0.5f + i * (MathF.PI / 5f);
            float aj = -MathF.PI * 0.5f + j * (MathF.PI / 5f);
            float ri = (i % 2 == 0) ? rOuter : rInner;
            float rj = (j % 2 == 0) ? rOuter : rInner;
            float xi = ri * MathF.Cos(ai), yi = ri * MathF.Sin(ai);
            float xj = rj * MathF.Cos(aj), yj = rj * MathF.Sin(aj);

            if (((yi > dy) != (yj > dy)) &&
                (dx < (xj - xi) * (dy - yi) / (yj - yi) + xi))
            {
                inside = !inside;
            }
        }
        return inside;
    }

    private static bool IsInsideOrnamentTree(float x, float y, float w, float h)
    {
        float cx = w * 0.5f;
        float bodyTop = h - w;
        float loopOuterR = w * 0.095f;
        float loopCy = MathF.Max(loopOuterR + 0.4f, bodyTop - loopOuterR * 0.25f);

        if (IsInsideHangingLoop(x, y, cx, loopCy, w))
            return true;

        // Small collar bridging tree tip into loop
        if (MathF.Abs(x - cx) <= w * 0.06f && y >= loopCy + w * 0.04f && y <= bodyTop + w * 0.07f)
            return true;

        float ny = (y - bodyTop) / w;
        if (ny < 0f || ny > 0.99f)
            return false;

        float nx = MathF.Abs(x - cx) / (w * 0.5f);

        // 3 symmetrical pine tiers + sturdy bottom trunk
        if (ny <= 0.36f && nx <= (ny / 0.36f) * 0.56f + 0.04f)
            return true;
        if (ny >= 0.23f && ny <= 0.62f && nx <= 0.16f + ((ny - 0.23f) / 0.39f) * 0.64f)
            return true;
        if (ny >= 0.47f && ny <= 0.86f && nx <= 0.24f + ((ny - 0.47f) / 0.39f) * 0.74f)
            return true;
        if (ny >= 0.85f && ny <= 0.99f && nx <= 0.20f)
            return true;

        return false;
    }

    private static bool IsInsideOrnamentHeart(float x, float y, float w, float h)
    {
        float cx = w * 0.5f;
        float bodyTop = h - w;
        float bodyCy = bodyTop + w * 0.50f;
        float scale = w * 0.42f;

        float hx = (x - cx) / scale;
        float hy = (bodyCy - y) / scale + 0.12f;

        float t = hx * hx + hy * hy - 1f;
        if (t * t * t - hx * hx * hy * hy * hy <= 0f)
            return true;

        // Top hanging loop neatly nestled above the heart's center dip with a small stem
        float dipY = bodyCy - (1.0f - 0.12f) * scale;
        float loopOuterR = w * 0.095f;
        float loopCy = MathF.Max(loopOuterR + 0.4f, bodyTop - loopOuterR * 0.15f);
        if (IsInsideHangingLoop(x, y, cx, loopCy, w))
            return true;

        if (MathF.Abs(x - cx) <= w * 0.065f && y >= loopCy + w * 0.04f && y <= dipY + w * 0.08f)
            return true;

        return false;
    }

    private static bool IsInsideOrnamentBell(float x, float y, float w, float h)
    {
        float cx = w * 0.5f;
        float bodyTop = h - w;
        float loopOuterR = w * 0.095f;
        float loopCy = MathF.Max(loopOuterR + 0.4f, bodyTop - loopOuterR * 0.15f);

        if (IsInsideHangingLoop(x, y, cx, loopCy, w))
            return true;

        // Collar connecting bell dome to loop
        if (MathF.Abs(x - cx) <= w * 0.07f && y >= loopCy + w * 0.04f && y <= bodyTop + w * 0.10f)
            return true;

        float ny = (y - bodyTop) / w;
        float nx = MathF.Abs(x - cx) / (w * 0.5f);

        // Bell top dome (0.04 .. 0.28)
        if (ny >= 0.04f && ny <= 0.28f)
        {
            float dy = (0.28f - ny) / 0.24f;
            float maxHalf = 0.54f * MathF.Sqrt(MathF.Max(0f, 1f - dy * dy));
            if (nx <= maxHalf) return true;
        }

        // Flaring bell skirt (0.27 .. 0.78)
        if (ny >= 0.27f && ny <= 0.78f)
        {
            float u = (ny - 0.27f) / 0.51f;
            float maxHalf = 0.54f + 0.42f * MathF.Pow(u, 1.45f);
            if (nx <= maxHalf) return true;
        }

        // Rounded bottom rim (0.76 .. 0.85)
        if (ny >= 0.76f && ny <= 0.85f && nx <= 0.96f)
            return true;

        // Bell clapper bead at the bottom center
        float clapCy = bodyTop + w * 0.85f;
        float clapR = w * 0.135f;
        float cdx = x - cx;
        float cdy = y - clapCy;
        if (cdx * cdx + cdy * cdy <= clapR * clapR)
            return true;

        return false;
    }

    private static bool IsInsideOrnamentSnowflake(float x, float y, float w, float h)
    {
        float cx = w * 0.5f;
        float bodyTop = h - w;
        float centerCy = bodyTop + w * 0.50f;
        float maxR = w * 0.50f;

        float dx = x - cx;
        float dy = y - centerCy;
        float r = MathF.Sqrt(dx * dx + dy * dy);
        float angle = MathF.Atan2(dy, dx);

        // Festive 8-petal scalloped snowflake medallion (wide smooth center + 8 bold petals)
        float boundaryR = maxR * (0.83f + 0.16f * MathF.Cos(8f * (angle + MathF.PI * 0.5f)));
        if (r <= boundaryR)
            return true;

        // Top hanging loop anchored cleanly into the top petal
        float loopOuterR = w * 0.095f;
        float loopCy = MathF.Max(loopOuterR + 0.4f, bodyTop - loopOuterR * 0.25f);
        if (IsInsideHangingLoop(x, y, cx, loopCy, w))
            return true;

        if (MathF.Abs(x - cx) <= w * 0.065f && y >= loopCy + w * 0.04f && y <= bodyTop + w * 0.08f)
            return true;

        return false;
    }

    private static bool IsInsideRoundedRect(float x, float y, float w, float h, float r)
    {
        if (r <= 0.01f) return true;
        r = MathF.Min(r, MathF.Min(w, h) * 0.5f);

        float dx = 0f;
        if (x < r) dx = r - x;
        else if (x > w - r) dx = x - (w - r);

        float dy = 0f;
        if (y < r) dy = r - y;
        else if (y > h - r) dy = y - (h - r);

        return dx * dx + dy * dy <= r * r;
    }

    private static RgbColor AdjustColor(RgbColor c, float brightness, float contrast, float gamma)
    {
        if (MathF.Abs(brightness) < 1e-4f && MathF.Abs(contrast) < 1e-4f && MathF.Abs(gamma - 1f) < 1e-4f)
            return c;

        float factor = (1f + contrast) / MathF.Max(0.2f, 1f - contrast * 0.8f);
        float invGamma = 1f / Math.Clamp(gamma, 0.4f, 2.5f);

        byte Adj(byte v)
        {
            float n = v / 255f;
            n = (n - 0.5f) * factor + 0.5f + brightness;
            n = Math.Clamp(n, 0f, 1f);
            n = MathF.Pow(n, invGamma);
            return (byte)Math.Clamp(MathF.Round(n * 255f), 0, 255);
        }

        return new RgbColor(Adj(c.R), Adj(c.G), Adj(c.B));
    }

    private static int FindNearestPaletteIndex(RgbColor color, CieLabColor[] paletteLab)
    {
        CieLabColor lab = CieLabColor.FromRgb(color);
        int best = 0;
        float bestDist = float.MaxValue;
        for (int i = 0; i < paletteLab.Length; i++)
        {
            float d = CieLabColor.DeltaESquared(lab, paletteLab[i]);
            if (d < bestDist)
            {
                bestDist = d;
                best = i;
            }
        }
        return best;
    }

    private static void DistributeError(
        float[] bufR, float[] bufG, float[] bufB, bool[] activeMask,
        int w, int h, int x, int y,
        float errR, float errG, float errB, float weight)
    {
        if (x < 0 || x >= w || y < 0 || y >= h) return;
        int idx = y * w + x;
        if (!activeMask[idx]) return;
        bufR[idx] += errR * weight;
        bufG[idx] += errG * weight;
        bufB[idx] += errB * weight;
    }

    private static void DespecklePass(int[] colorIndices, bool[] activeMask, int w, int h, int k)
    {
        int[] copy = (int[])colorIndices.Clone();
        Span<int> counts = stackalloc int[4];

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int idx = y * w + x;
                if (!activeMask[idx]) continue;

                int current = copy[idx];
                counts.Clear();
                int sameNeighbors = 0;
                int totalNeighbors = 0;

                for (int dy = -1; dy <= 1; dy++)
                {
                    int ny = y + dy;
                    if (ny < 0 || ny >= h) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = x + dx;
                        if (nx < 0 || nx >= w) continue;

                        int nIdx = ny * w + nx;
                        if (!activeMask[nIdx]) continue;

                        int nc = copy[nIdx];
                        if (nc >= 0 && nc < k)
                        {
                            counts[nc]++;
                            totalNeighbors++;
                            if (nc == current) sameNeighbors++;
                        }
                    }
                }

                // Replace isolated 1-2px speckles with dominant neighbor color
                if (totalNeighbors >= 4 && sameNeighbors <= 1)
                {
                    int bestColor = current;
                    int bestCount = -1;
                    for (int c = 0; c < k; c++)
                    {
                        if (counts[c] > bestCount)
                        {
                            bestCount = counts[c];
                            bestColor = c;
                        }
                    }
                    colorIndices[idx] = bestColor;
                }
            }
        }
    }

    private static SKBitmap? ApplyCropAndAspect(SKBitmap src, ConversionSettings settings)
    {
        bool enforceBookmark = settings.Shape == ShapeFrame.Bookmark;
        bool enforceOrnament = IsOrnamentShape(settings.Shape);
        bool hasZoom = settings.CropZoom > 1.01f;
        if (!enforceBookmark && !enforceOrnament && !hasZoom)
            return null;

        float srcW = src.Width;
        float srcH = src.Height;

        if (enforceOrnament)
        {
            // Place a clean 1:1 square crop of the photo into the main circular bauble (bottom 1:1 area),
            // leaving the top 0.22*w cap & hanging loop solid/clean so the hanging hole never cuts through faces!
            float side = MathF.Min(srcW, srcH) / settings.CropZoom;
            float maxX = MathF.Max(0f, (srcW - side) * 0.5f);
            float maxY = MathF.Max(0f, (srcH - side) * 0.5f);
            float ocx = srcW * 0.5f + settings.CropOffsetX * maxX;
            float ocy = srcH * 0.5f + settings.CropOffsetY * maxY;
            int sLeft = Math.Clamp((int)MathF.Round(ocx - side * 0.5f), 0, Math.Max(0, src.Width - 8));
            int sTop = Math.Clamp((int)MathF.Round(ocy - side * 0.5f), 0, Math.Max(0, src.Height - 8));
            int sSize = Math.Clamp((int)MathF.Round(side), 8, Math.Min(src.Width - sLeft, src.Height - sTop));

            int outW = sSize;
            int capH = (int)MathF.Round(sSize * 0.22f);
            int outH = sSize + capH;

            var ornamentBmp = new SKBitmap(new SKImageInfo(outW, outH, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            using (var canvas = new SKCanvas(ornamentBmp))
            using (var img = SKImage.FromBitmap(src))
            {
                // Clean bright cap/loop fill (prints thick & sturdy in top/light filament!)
                canvas.Clear(new SKColor(235, 235, 235, 255));
                canvas.DrawImage(img, new SKRect(sLeft, sTop, sLeft + sSize, sTop + sSize), new SKRect(0, capH, outW, outH), SKSamplingOptions.Default);
            }
            return ornamentBmp;
        }

        // Bookmark: 1:3 ratio (50x150 mm).
        float targetAspect = enforceBookmark ? (1f / 3f) : (srcW / srcH);
        float srcAspect = srcW / srcH;

        float baseCropW;
        float baseCropH;
        if (srcAspect > targetAspect)
        {
            baseCropH = srcH;
            baseCropW = srcH * targetAspect;
        }
        else
        {
            baseCropW = srcW;
            baseCropH = srcW / targetAspect;
        }

        float cropW = MathF.Max(8f, baseCropW / settings.CropZoom);
        float cropH = MathF.Max(8f, baseCropH / settings.CropZoom);

        float maxPanX = MathF.Max(0f, (srcW - cropW) * 0.5f);
        float maxPanY = MathF.Max(0f, (srcH - cropH) * 0.5f);

        float cx = srcW * 0.5f + settings.CropOffsetX * maxPanX;
        float cy = srcH * 0.5f + settings.CropOffsetY * maxPanY;

        int left = Math.Clamp((int)MathF.Round(cx - cropW * 0.5f), 0, Math.Max(0, src.Width - 8));
        int top = Math.Clamp((int)MathF.Round(cy - cropH * 0.5f), 0, Math.Max(0, src.Height - 8));
        int w = Math.Clamp((int)MathF.Round(cropW), 8, src.Width - left);
        int h = Math.Clamp((int)MathF.Round(cropH), 8, src.Height - top);

        var cropped = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var canvas = new SKCanvas(cropped))
        using (var img = SKImage.FromBitmap(src))
        {
            canvas.DrawImage(img, new SKRect(left, top, left + w, top + h), new SKRect(0, 0, w, h), SKSamplingOptions.Default);
        }
        return cropped;
    }

    private static void ApplyLocalContrast(RgbColor[] pixels, int w, int h, float strength)
    {
        // Fast separable 5-radius local mean (clarity / micro-contrast boost for crisp 0.4mm nozzle details)
        const int radius = 4;
        var horizR = new float[w * h];
        var horizG = new float[w * h];
        var horizB = new float[w * h];

        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int x0 = Math.Max(0, x - radius);
                int x1 = Math.Min(w - 1, x + radius);
                int cnt = x1 - x0 + 1;
                int sr = 0, sg = 0, sb = 0;
                for (int kx = x0; kx <= x1; kx++)
                {
                    RgbColor p = pixels[row + kx];
                    sr += p.R; sg += p.G; sb += p.B;
                }
                horizR[row + x] = sr / (float)cnt;
                horizG[row + x] = sg / (float)cnt;
                horizB[row + x] = sb / (float)cnt;
            }
        }

        float gain = strength * 0.85f;
        for (int y = 0; y < h; y++)
        {
            int y0 = Math.Max(0, y - radius);
            int y1 = Math.Min(h - 1, y + radius);
            int cnt = y1 - y0 + 1;

            for (int x = 0; x < w; x++)
            {
                float mr = 0, mg = 0, mb = 0;
                for (int ky = y0; ky <= y1; ky++)
                {
                    int idx = ky * w + x;
                    mr += horizR[idx];
                    mg += horizG[idx];
                    mb += horizB[idx];
                }
                mr /= cnt; mg /= cnt; mb /= cnt;

                int cIdx = y * w + x;
                RgbColor c = pixels[cIdx];
                byte r = (byte)Math.Clamp(MathF.Round(c.R + (c.R - mr) * gain), 0, 255);
                byte g = (byte)Math.Clamp(MathF.Round(c.G + (c.G - mg) * gain), 0, 255);
                byte b = (byte)Math.Clamp(MathF.Round(c.B + (c.B - mb) * gain), 0, 255);
                pixels[cIdx] = new RgbColor(r, g, b);
            }
        }
    }

    private static void ApplyEdgePreservingHeightSmoothing(
        int w,
        int h,
        bool[] activeMask,
        float[] heightMapMm,
        float smoothing,
        float firstLayerMm,
        float layerHeightMm,
        List<HueForgeLayerEntry> lut)
    {
        float[] copy = (float[])heightMapMm.Clone();
        // Edge threshold: preserve real tonal edges (> 3 layers jump) while smoothing tiny 1-2 layer jitter
        float sigmaZ = MathF.Max(layerHeightMm * 2.5f, 0.22f);
        float invTwoSigmaSq = 1f / (2f * sigmaZ * sigmaZ);
        float blend = Math.Clamp(smoothing, 0f, 1f);
        float minH = lut[0].HeightMm;
        float maxH = lut[^1].HeightMm;

        for (int y = 1; y < h - 1; y++)
        {
            for (int x = 1; x < w - 1; x++)
            {
                int idx = y * w + x;
                if (!activeMask[idx]) continue;

                float center = copy[idx];
                float sumW = 1.0f;
                float sumH = center;

                for (int dy = -1; dy <= 1; dy++)
                {
                    int row = (y + dy) * w;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nIdx = row + x + dx;
                        if (!activeMask[nIdx]) continue;

                        float nh = copy[nIdx];
                        float diff = nh - center;
                        float spatial = (dx == 0 || dy == 0) ? 0.65f : 0.35f;
                        float weight = spatial * MathF.Exp(-(diff * diff) * invTwoSigmaSq) * blend;
                        sumW += weight;
                        sumH += nh * weight;
                    }
                }

                float smoothed = Math.Clamp(sumH / sumW, minH, maxH);
                heightMapMm[idx] = HueForgeOpticalSimulator.SnapToLayer(smoothed, firstLayerMm, layerHeightMm);
            }
        }
    }

    private static void ApplyUnsharpMask(RgbColor[] pixels, int w, int h, float amount)
    {
        var copy = (RgbColor[])pixels.Clone();
        for (int y = 1; y < h - 1; y++)
        {
            for (int x = 1; x < w - 1; x++)
            {
                int idx = y * w + x;
                RgbColor c = copy[idx];

                // 3x3 box blur approximation
                int blurR = 0, blurG = 0, blurB = 0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int row = (y + dy) * w;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        RgbColor n = copy[row + x + dx];
                        blurR += n.R;
                        blurG += n.G;
                        blurB += n.B;
                    }
                }

                float avgR = blurR / 9f;
                float avgG = blurG / 9f;
                float avgB = blurB / 9f;

                byte r = (byte)Math.Clamp(MathF.Round(c.R + (c.R - avgR) * amount), 0, 255);
                byte g = (byte)Math.Clamp(MathF.Round(c.G + (c.G - avgG) * amount), 0, 255);
                byte b = (byte)Math.Clamp(MathF.Round(c.B + (c.B - avgB) * amount), 0, 255);
                pixels[idx] = new RgbColor(r, g, b);
            }
        }
    }

    private static SKBitmap DecodeAutoOriented(byte[] imageBytes)
    {
        using var codec = SKCodec.Create(new MemoryStream(imageBytes))
            ?? throw new InvalidOperationException("Nepalaikomas arba pažeistas nuotraukos formatas. Naudokite PNG, JPG, WebP arba BMP (jei iPhone .HEIC — išsaugokite kaip JPG/PNG).");

        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var bmp = new SKBitmap(info);
        SKCodecResult result = codec.GetPixels(info, bmp.GetPixels());
        if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
        {
            bmp.Dispose();
            throw new InvalidOperationException($"Failed to decode image ({result}).");
        }

        SKEncodedOrigin origin = codec.EncodedOrigin;
        if (origin == SKEncodedOrigin.TopLeft)
            return bmp;

        bool swapAxes = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int targetW = swapAxes ? bmp.Height : bmp.Width;
        int targetH = swapAxes ? bmp.Width : bmp.Height;

        var oriented = new SKBitmap(new SKImageInfo(targetW, targetH, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var canvas = new SKCanvas(oriented))
        {
            switch (origin)
            {
                case SKEncodedOrigin.TopRight:
                    canvas.Scale(-1, 1, targetW / 2f, targetH / 2f);
                    break;
                case SKEncodedOrigin.BottomRight:
                    canvas.RotateDegrees(180, targetW / 2f, targetH / 2f);
                    break;
                case SKEncodedOrigin.BottomLeft:
                    canvas.Scale(1, -1, targetW / 2f, targetH / 2f);
                    break;
                case SKEncodedOrigin.RightTop:
                    canvas.Translate(targetW, 0);
                    canvas.RotateDegrees(90);
                    break;
                case SKEncodedOrigin.LeftBottom:
                    canvas.Translate(0, targetH);
                    canvas.RotateDegrees(270);
                    break;
                case SKEncodedOrigin.LeftTop:
                    canvas.Scale(-1, 1, targetW / 2f, 0);
                    canvas.Translate(targetW, 0);
                    canvas.RotateDegrees(90);
                    break;
                case SKEncodedOrigin.RightBottom:
                    canvas.Scale(-1, 1, targetW / 2f, 0);
                    canvas.Translate(0, targetH);
                    canvas.RotateDegrees(270);
                    break;
            }
            using var srcImg = SKImage.FromBitmap(bmp);
            canvas.DrawImage(srcImg, 0, 0, SKSamplingOptions.Default);
        }

        bmp.Dispose();
        return oriented;
    }

    private static byte[] EncodePreviewPng(int gridW, int gridH, bool[] activeMask, RgbColor[] simulatedPixels, int targetMaxEdge)
    {
        using var bmp = new SKBitmap(new SKImageInfo(gridW, gridH, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        for (int y = 0; y < gridH; y++)
        {
            for (int x = 0; x < gridW; x++)
            {
                int idx = y * gridW + x;
                if (!activeMask[idx])
                {
                    bmp.SetPixel(x, y, SKColors.Transparent);
                }
                else
                {
                    RgbColor c = simulatedPixels[idx];
                    bmp.SetPixel(x, y, new SKColor(c.R, c.G, c.B, 255));
                }
            }
        }

        SKBitmap toEncode = bmp;
        SKBitmap? scaled = null;
        try
        {
            if (Math.Max(gridW, gridH) != targetMaxEdge)
            {
                double scale = targetMaxEdge / (double)Math.Max(gridW, gridH);
                int w = Math.Max(1, (int)Math.Round(gridW * scale));
                int h = Math.Max(1, (int)Math.Round(gridH * scale));
                scaled = bmp.Resize(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul), SKSamplingOptions.Default);
                if (scaled is not null)
                    toEncode = scaled;
            }

            using SKImage skImg = SKImage.FromBitmap(toEncode);
            using SKData data = skImg.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
        finally
        {
            scaled?.Dispose();
        }
    }
}
