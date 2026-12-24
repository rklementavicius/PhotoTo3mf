using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using PhotoTo3mf.Application.Interfaces;
using PhotoTo3mf.Domain.Models;

namespace PhotoTo3mf.Infrastructure.Export;

public sealed class ThreeMfRemapperService : IThreeMfRemapperService
{
    private const string NsCore = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
    private const string NsProd = "http://schemas.microsoft.com/3dmanufacturing/production/2015/06";
    private const int MaxPreviewTriangles = 140_000;

    private static readonly string[] DefaultPalette =
    [
        "#141417", "#F8FAFC", "#DC2626", "#2563EB",
        "#F59E0B", "#16A34A", "#7C3AED", "#06B6D4"
    ];

    public ServiceResult<ThreeMfInspectResult> Inspect(byte[] archiveBytes, string fileName)
    {
        if (archiveBytes is null || archiveBytes.Length == 0)
            return ServiceResult<ThreeMfInspectResult>.Fail("Tuščias .3mf failas.");

        try
        {
            using var ms = new MemoryStream(archiveBytes);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);

            // 1. Read project_settings.config (filament_colour, filament_type)
            var projectColors = new List<string>();
            var projectTypes = new List<string>();
            bool hasProjectSettings = false;
            ZipArchiveEntry? projEntry = FindEntry(zip, "Metadata/project_settings.config");
            if (projEntry is not null)
            {
                hasProjectSettings = true;
                ParseProjectSettings(projEntry, projectColors, projectTypes);
            }

            // 2. Read slice_info.config as fallback for filament colors/types
            var sliceColors = new Dictionary<int, (string Hex, string Type)>();
            ZipArchiveEntry? sliceEntry = FindEntry(zip, "Metadata/slice_info.config");
            if (sliceEntry is not null)
            {
                ParseSliceInfo(sliceEntry, sliceColors);
            }

            // 3. Read model_settings.config (parts & extruder mappings)
            var parts = new List<ThreeMfPartInfo>();
            var objectDefaultExtruders = new Dictionary<string, int>();
            var partExtrudersById = new Dictionary<string, int>();
            ZipArchiveEntry? modelSettingsEntry = FindEntry(zip, "Metadata/model_settings.config");
            if (modelSettingsEntry is not null)
            {
                ParseModelSettings(modelSettingsEntry, parts, objectDefaultExtruders, partExtrudersById);
            }

            // 4. Read custom_gcode_per_layer.xml (HueForge Z-layer tool changes)
            var layerSwaps = new List<ThreeMfLayerSwapInfo>();
            ZipArchiveEntry? layerEntry = FindEntry(zip, "Metadata/custom_gcode_per_layer.xml");
            if (layerEntry is not null)
            {
                ParseCustomGcodePerLayer(layerEntry, layerSwaps);
            }

            // 5. Read 3D/3dmodel.model (basematerials, external object paths, inline meshes)
            var baseMaterials = new List<(string Name, string Hex)>();
            var modelEntriesToParse = new List<(ZipArchiveEntry Entry, int DefaultExtruder)>();
            var visitedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            ZipArchiveEntry? mainModelEntry = FindEntry(zip, "3D/3dmodel.model");
            if (mainModelEntry is null)
                return ServiceResult<ThreeMfInspectResult>.Fail("Faile nerastas 3D/3dmodel.model — tai nėra galiojantis .3mf archyvas.");

            var externalPaths = ExtractMainModelMeta(mainModelEntry, baseMaterials);
            foreach (string extPath in externalPaths)
            {
                string norm = extPath.TrimStart('/');
                if (visitedPaths.Add(norm))
                {
                    ZipArchiveEntry? ext = FindEntry(zip, norm);
                    if (ext is not null)
                        modelEntriesToParse.Add((ext, 1));
                }
            }
            modelEntriesToParse.Add((mainModelEntry, 1));

            // 6. Stream vertices & triangles to build compact live 3D preview & detect paint_color / bounds
            var parsedMeshes = new List<ParsedSubMesh>();
            bool hasPaintColors = false;
            var detectedPaintSlots = new HashSet<int>();
            int totalTriangles = 0;

            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;

            foreach (var (entry, _) in modelEntriesToParse)
            {
                ParseMeshesFromModelEntry(
                    entry,
                    partExtrudersById,
                    objectDefaultExtruders,
                    parsedMeshes,
                    ref hasPaintColors,
                    detectedPaintSlots,
                    ref totalTriangles,
                    ref minX, ref minY, ref minZ,
                    ref maxX, ref maxY, ref maxZ);
            }

            if (totalTriangles == 0 || minX > maxX)
            {
                minX = minY = minZ = 0;
                maxX = maxY = maxZ = 0;
            }

            float widthMm = MathF.Round(MathF.Max(0, maxX - minX), 2);
            float heightMm = MathF.Round(MathF.Max(0, maxY - minY), 2);
            float depthMm = MathF.Round(MathF.Max(0, maxZ - minZ), 2);

            // 7. Consolidate all detected filament slots (1-based)
            var slotSet = new SortedSet<int>();
            foreach (ThreeMfPartInfo p in parts)
                slotSet.Add(Math.Max(1, p.Extruder));
            foreach (ThreeMfLayerSwapInfo s in layerSwaps)
                slotSet.Add(Math.Max(1, s.Extruder));
            foreach (int ps in detectedPaintSlots)
                slotSet.Add(Math.Max(1, ps));
            for (int i = 0; i < baseMaterials.Count; i++)
                slotSet.Add(i + 1);
            if (slotSet.Count == 0)
            {
                int fallbackCount = Math.Max(1, Math.Min(4, projectColors.Count));
                for (int i = 1; i <= fallbackCount; i++) slotSet.Add(i);
            }

            // Build slot descriptions
            var slots = new List<ThreeMfSlotInfo>();
            int baseExtruder = parts.Count > 0 ? Math.Max(1, parts[0].Extruder) : 1;

            foreach (int slotNum in slotSet)
            {
                string hex = ResolveSlotColor(slotNum, projectColors, sliceColors, layerSwaps, baseMaterials);
                string mat = ResolveSlotMaterial(slotNum, projectTypes, sliceColors);
                string name = ResolveSlotName(slotNum, baseMaterials, parts);
                string usage = BuildSlotUsageSummary(slotNum, baseExtruder, parts, layerSwaps, detectedPaintSlots);
                slots.Add(new ThreeMfSlotInfo(slotNum, name, hex, mat, usage));
            }

            var slotLookup = slots.ToDictionary(s => s.SourceSlot);

            // 8. Build grouped preview parts (by Z-band if HueForge layer swaps exist, else by triangle paint_color/part extruder)
            var previewParts = BuildPreviewParts(
                parsedMeshes,
                layerSwaps,
                slotLookup,
                minX, minY, minZ,
                totalTriangles);

            // 9. Extract thumbnail if present
            string? thumbDataUrl = ExtractThumbnailDataUrl(zip);

            string detectedFormat = layerSwaps.Count > 0
                ? "HueForge / Z-Sluoksnių keitimas"
                : hasPaintColors
                    ? "Nuspalvintas 3MF (Paint Color)"
                    : parts.Select(p => p.Extruder).Distinct().Count() > 1 || baseMaterials.Count > 1
                        ? "Daugiaspalvis (Multi-Part)"
                        : "Vienspalvis 3MF";

            return ServiceResult<ThreeMfInspectResult>.Ok(new ThreeMfInspectResult(
                Path.GetFileName(fileName),
                detectedFormat,
                hasProjectSettings,
                layerSwaps.Count > 0,
                hasPaintColors,
                widthMm,
                heightMm,
                depthMm,
                totalTriangles,
                thumbDataUrl,
                slots,
                parts,
                layerSwaps.OrderBy(s => s.TopZMm).ToList(),
                previewParts));
        }
        catch (Exception ex)
        {
            return ServiceResult<ThreeMfInspectResult>.Fail($"Nepavyko nuskaityti .3mf failo: {ex.Message}");
        }
    }

    public ServiceResult<ThreeMfRemapExportResult> ApplyRemap(byte[] archiveBytes, string fileName, ThreeMfRemapRequest request)
    {
        if (archiveBytes is null || archiveBytes.Length == 0)
            return ServiceResult<ThreeMfRemapExportResult>.Fail("Tuščias .3mf failas.");

        try
        {
            var mappingBySource = request.SlotMappings
                .GroupBy(m => m.SourceSlot)
                .ToDictionary(g => g.Key, g => g.First());

            int MapExtruder(int src)
            {
                if (mappingBySource.TryGetValue(src, out ThreeMfRemapSlotMapping? m))
                    return Math.Clamp(m.TargetSlot, 1, 4);
                return Math.Clamp(src, 1, 4);
            }

            string MapColor(int src, string fallback)
            {
                if (mappingBySource.TryGetValue(src, out ThreeMfRemapSlotMapping? m))
                    return RgbColor.FromHex(m.TargetHexColor, RgbColor.FromHex(fallback)).ToHex();
                return fallback;
            }

            // Build target slot color/material lookup (1..4)
            var targetSlotInfo = new Dictionary<int, ThreeMfRemapSlotMapping>();
            foreach (ThreeMfRemapSlotMapping m in request.SlotMappings)
            {
                int t = Math.Clamp(m.TargetSlot, 1, 4);
                targetSlotInfo[t] = m;
            }

            using var inMs = new MemoryStream(archiveBytes);
            using var inZip = new ZipArchive(inMs, ZipArchiveMode.Read);

            // Detect existing Z-swaps and model Z-min if painting Z-layers onto mesh
            var effectiveSwaps = new List<ThreeMfLayerSwapInfo>();
            if (request.LayerSwaps is not null && request.LayerSwaps.Count > 0)
            {
                effectiveSwaps = request.LayerSwaps
                    .OrderBy(s => s.TopZMm)
                    .Select(s => new ThreeMfLayerSwapInfo
                    {
                        TopZMm = s.TopZMm,
                        Extruder = Math.Clamp(s.Extruder, 1, 4),
                        HexColor = RgbColor.FromHex(s.HexColor, new RgbColor(255, 255, 255)).ToHex()
                    })
                    .ToList();
            }
            else
            {
                ZipArchiveEntry? origLayerEntry = FindEntry(inZip, "Metadata/custom_gcode_per_layer.xml");
                if (origLayerEntry is not null)
                {
                    var parsedSwaps = new List<ThreeMfLayerSwapInfo>();
                    ParseCustomGcodePerLayer(origLayerEntry, parsedSwaps);
                    effectiveSwaps = parsedSwaps
                        .OrderBy(s => s.TopZMm)
                        .Select(s => new ThreeMfLayerSwapInfo
                        {
                            TopZMm = s.TopZMm,
                            Extruder = MapExtruder(s.Extruder),
                            HexColor = MapColor(s.Extruder, s.HexColor)
                        })
                        .ToList();
                }
            }

            int baseSourceExtruder = 1;
            ZipArchiveEntry? msEntry = FindEntry(inZip, "Metadata/model_settings.config");
            if (msEntry is not null)
            {
                var tmpParts = new List<ThreeMfPartInfo>();
                var tmpObj = new Dictionary<string, int>();
                var tmpPart = new Dictionary<string, int>();
                ParseModelSettings(msEntry, tmpParts, tmpObj, tmpPart);
                if (tmpParts.Count > 0)
                    baseSourceExtruder = Math.Max(1, tmpParts[0].Extruder);
            }
            int baseTargetExtruder = MapExtruder(baseSourceExtruder);

            using var outMs = new MemoryStream();
            using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
            {
                bool wroteCustomGcode = false;

                foreach (ZipArchiveEntry entry in inZip.Entries)
                {
                    string norm = entry.FullName.Replace('\\', '/');

                    // Optionally strip Bambu/printer-specific project_settings.config so Kobra 3 profile is never overwritten
                    if (request.StripPrinterProfile && norm.Equals("Metadata/project_settings.config", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // Rewrite Metadata/model_settings.config
                    if (norm.Equals("Metadata/model_settings.config", StringComparison.OrdinalIgnoreCase))
                    {
                        string rewritten = RewriteModelSettings(entry, MapExtruder);
                        WriteUtf8(outZip, entry.FullName, rewritten);
                        continue;
                    }

                    // Rewrite Metadata/custom_gcode_per_layer.xml
                    if (norm.Equals("Metadata/custom_gcode_per_layer.xml", StringComparison.OrdinalIgnoreCase))
                    {
                        if (effectiveSwaps.Count > 0)
                        {
                            WriteUtf8(outZip, entry.FullName, BuildCustomGcodePerLayerXml(effectiveSwaps));
                            wroteCustomGcode = true;
                        }
                        continue;
                    }

                    // Rewrite Metadata/project_settings.config (update filament_colour & filament_type)
                    if (norm.Equals("Metadata/project_settings.config", StringComparison.OrdinalIgnoreCase))
                    {
                        string rewritten = RewriteProjectSettings(entry, targetSlotInfo, mappingBySource);
                        WriteUtf8(outZip, entry.FullName, rewritten);
                        continue;
                    }

                    // Rewrite Metadata/slice_info.config
                    if (norm.Equals("Metadata/slice_info.config", StringComparison.OrdinalIgnoreCase))
                    {
                        string rewritten = RewriteSliceInfo(entry, targetSlotInfo, MapExtruder);
                        WriteUtf8(outZip, entry.FullName, rewritten);
                        continue;
                    }

                    // Rewrite 3D/*.model and 3D/Objects/*.model (basematerials, paint_color remap, optional Z-layer triangle painting!)
                    if (norm.EndsWith(".model", StringComparison.OrdinalIgnoreCase))
                    {
                        bool paintZ = request.PaintZLayersOntoMesh && effectiveSwaps.Count > 0;
                        RewriteModelEntry(outZip, entry, mappingBySource, MapExtruder, paintZ, baseTargetExtruder, effectiveSwaps);
                        continue;
                    }

                    // Copy all other entries verbatim (thumbnails, rels, content types, etc.)
                    ZipArchiveEntry copy = outZip.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                    using Stream srcStream = entry.Open();
                    using Stream dstStream = copy.Open();
                    srcStream.CopyTo(dstStream);
                }

                // If user added new Z-layer swaps to a file that didn't previously have custom_gcode_per_layer.xml
                if (!wroteCustomGcode && effectiveSwaps.Count > 0)
                {
                    WriteUtf8(outZip, "Metadata/custom_gcode_per_layer.xml", BuildCustomGcodePerLayerXml(effectiveSwaps));
                }
            }

            string stem = Path.GetFileNameWithoutExtension(string.IsNullOrWhiteSpace(fileName) ? "model" : fileName);
            string outName = $"{stem}_remapped.3mf";
            return ServiceResult<ThreeMfRemapExportResult>.Ok(new ThreeMfRemapExportResult(outName, outMs.ToArray()));
        }
        catch (Exception ex)
        {
            return ServiceResult<ThreeMfRemapExportResult>.Fail($"Nepavyko pakeisti .3mf spalvų: {ex.Message}");
        }
    }

    // ==================== Parsing Helpers ====================

    private sealed class ParsedSubMesh
    {
        public string ObjectId { get; init; } = "1";
        public int DefaultExtruder { get; init; } = 1;
        public List<Vec3> Vertices { get; } = [];
        public List<(int V0, int V1, int V2, int Extruder)> Triangles { get; } = [];
    }

    private static ZipArchiveEntry? FindEntry(ZipArchive zip, string path)
    {
        string target = path.Replace('\\', '/').TrimStart('/');
        return zip.Entries.FirstOrDefault(e =>
            e.FullName.Replace('\\', '/').TrimStart('/').Equals(target, StringComparison.OrdinalIgnoreCase));
    }

    private static void ParseProjectSettings(ZipArchiveEntry entry, List<string> colors, List<string> types)
    {
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        string text = reader.ReadToEnd();
        try
        {
            using JsonDocument doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("filament_colour", out JsonElement colArr) && colArr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement el in colArr.EnumerateArray())
                {
                    string? hex = el.GetString();
                    if (!string.IsNullOrWhiteSpace(hex))
                        colors.Add(RgbColor.FromHex(hex, new RgbColor(200, 200, 200)).ToHex());
                }
            }

            if (doc.RootElement.TryGetProperty("filament_type", out JsonElement typeArr) && typeArr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement el in typeArr.EnumerateArray())
                {
                    string? t = el.GetString();
                    if (!string.IsNullOrWhiteSpace(t))
                        types.Add(t);
                }
            }
        }
        catch
        {
            // Ignore malformed JSON
        }
    }

    private static void ParseSliceInfo(ZipArchiveEntry entry, Dictionary<int, (string Hex, string Type)> sliceColors)
    {
        try
        {
            XDocument doc = XDocument.Load(entry.Open());
            foreach (XElement fil in doc.Descendants("filament"))
            {
                if (int.TryParse(fil.Attribute("id")?.Value, out int id))
                {
                    string hex = RgbColor.FromHex(fil.Attribute("color")?.Value, new RgbColor(200, 200, 200)).ToHex();
                    string type = fil.Attribute("type")?.Value ?? "PLA";
                    sliceColors[id] = (hex, type);
                }
            }
        }
        catch
        {
            // Ignore
        }
    }

    private static void ParseModelSettings(
        ZipArchiveEntry entry,
        List<ThreeMfPartInfo> parts,
        Dictionary<string, int> objExtruders,
        Dictionary<string, int> partExtruders)
    {
        try
        {
            XDocument doc = XDocument.Load(entry.Open());
            foreach (XElement obj in doc.Descendants("object"))
            {
                string objId = obj.Attribute("id")?.Value ?? "1";
                int objExt = ReadMetaInt(obj, "extruder", 1);
                objExtruders[objId] = objExt;

                foreach (XElement part in obj.Elements("part"))
                {
                    string partId = part.Attribute("id")?.Value ?? "1";
                    string name = ReadMetaString(part, "name") ?? ReadMetaString(obj, "name") ?? $"Part {partId}";
                    int ext = ReadMetaInt(part, "extruder", objExt);
                    int faceCount = 0;
                    XElement? stat = part.Element("mesh_stat");
                    if (stat is not null)
                        int.TryParse(stat.Attribute("face_count")?.Value, out faceCount);

                    partExtruders[partId] = ext;
                    parts.Add(new ThreeMfPartInfo(objId, partId, name, ext, faceCount));
                }
            }
        }
        catch
        {
            // Ignore
        }
    }

    private static void ParseCustomGcodePerLayer(ZipArchiveEntry entry, List<ThreeMfLayerSwapInfo> swaps)
    {
        try
        {
            XDocument doc = XDocument.Load(entry.Open());
            foreach (XElement layer in doc.Descendants("layer"))
            {
                string? gcode = layer.Attribute("gcode")?.Value;
                string? type = layer.Attribute("type")?.Value;
                if (!string.Equals(gcode, "tool_change", StringComparison.OrdinalIgnoreCase) && type != "2")
                    continue;

                if (float.TryParse(layer.Attribute("top_z")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float topZ) &&
                    int.TryParse(layer.Attribute("extruder")?.Value, out int ext))
                {
                    string hex = RgbColor.FromHex(layer.Attribute("color")?.Value, new RgbColor(255, 255, 255)).ToHex();
                    swaps.Add(new ThreeMfLayerSwapInfo
                    {
                        TopZMm = MathF.Round(topZ, 3),
                        Extruder = Math.Max(1, ext),
                        HexColor = hex
                    });
                }
            }
        }
        catch
        {
            // Ignore
        }
    }

    private static List<string> ExtractMainModelMeta(ZipArchiveEntry entry, List<(string Name, string Hex)> baseMaterials)
    {
        var extPaths = new List<string>();
        using Stream stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreWhitespace = true, IgnoreComments = true });

        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
                continue;

            if (reader.LocalName == "base")
            {
                string name = reader.GetAttribute("name") ?? $"Color {baseMaterials.Count + 1}";
                string hex = RgbColor.FromHex(reader.GetAttribute("displaycolor"), new RgbColor(200, 200, 200)).ToHex();
                baseMaterials.Add((name, hex));
            }
            else if (reader.LocalName == "component")
            {
                string? path = reader.GetAttribute("path", NsProd) ?? reader.GetAttribute("p:path");
                if (!string.IsNullOrWhiteSpace(path))
                    extPaths.Add(path);
            }
        }

        return extPaths;
    }

    private static void ParseMeshesFromModelEntry(
        ZipArchiveEntry entry,
        Dictionary<string, int> partExtrudersById,
        Dictionary<string, int> objectDefaultExtruders,
        List<ParsedSubMesh> output,
        ref bool hasPaintColors,
        HashSet<int> detectedPaintSlots,
        ref int totalTriangles,
        ref float minX, ref float minY, ref float minZ,
        ref float maxX, ref float maxY, ref float maxZ)
    {
        var inv = CultureInfo.InvariantCulture;
        using Stream stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreWhitespace = true, IgnoreComments = true });

        ParsedSubMesh? current = null;
        int currentObjPIndex = -1;

        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                switch (reader.LocalName)
                {
                    case "object":
                    {
                        string objId = reader.GetAttribute("id") ?? "1";
                        currentObjPIndex = int.TryParse(reader.GetAttribute("pindex"), out int pi) ? pi : -1;
                        int ext = partExtrudersById.TryGetValue(objId, out int pe) ? pe
                            : objectDefaultExtruders.TryGetValue(objId, out int oe) ? oe
                            : currentObjPIndex >= 0 ? currentObjPIndex + 1
                            : 1;

                        current = new ParsedSubMesh { ObjectId = objId, DefaultExtruder = Math.Max(1, ext) };
                        break;
                    }
                    case "vertex" when current is not null:
                    {
                        float x = float.Parse(reader.GetAttribute("x") ?? "0", inv);
                        float y = float.Parse(reader.GetAttribute("y") ?? "0", inv);
                        float z = float.Parse(reader.GetAttribute("z") ?? "0", inv);
                        current.Vertices.Add(new Vec3(x, y, z));
                        if (x < minX) minX = x;
                        if (y < minY) minY = y;
                        if (z < minZ) minZ = z;
                        if (x > maxX) maxX = x;
                        if (y > maxY) maxY = y;
                        if (z > maxZ) maxZ = z;
                        break;
                    }
                    case "triangle" when current is not null:
                    {
                        int v0 = int.Parse(reader.GetAttribute("v1") ?? "0", inv);
                        int v1 = int.Parse(reader.GetAttribute("v2") ?? "0", inv);
                        int v2 = int.Parse(reader.GetAttribute("v3") ?? "0", inv);

                        int ext = current.DefaultExtruder;
                        string? paint = reader.GetAttribute("paint_color");
                        if (!string.IsNullOrEmpty(paint))
                        {
                            hasPaintColors = true;
                            int paintedSlot = DecodePaintColorExtruder(paint);
                            if (paintedSlot > 0)
                            {
                                ext = paintedSlot;
                                detectedPaintSlots.Add(paintedSlot);
                            }
                        }
                        else if (int.TryParse(reader.GetAttribute("p1"), out int p1) && currentObjPIndex >= 0)
                        {
                            ext = p1 + 1;
                        }

                        current.Triangles.Add((v0, v1, v2, ext));
                        totalTriangles++;
                        break;
                    }
                }
            }
            else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "object")
            {
                if (current is not null && current.Triangles.Count > 0)
                    output.Add(current);
                current = null;
            }
        }
    }

    private static List<PreviewMeshPartDto> BuildPreviewParts(
        List<ParsedSubMesh> meshes,
        List<ThreeMfLayerSwapInfo> layerSwaps,
        Dictionary<int, ThreeMfSlotInfo> slotLookup,
        float minX, float minY, float minZ,
        int totalTriangles)
    {
        if (totalTriangles == 0)
            return [];

        var sortedSwaps = layerSwaps.OrderBy(s => s.TopZMm).ToList();
        int stride = Math.Max(1, (int)Math.Ceiling(totalTriangles / (double)MaxPreviewTriangles));

        // Group triangles by source slot so the frontend can recolor every slot live in Three.js!
        var buckets = new Dictionary<int, (List<float> Pos, List<uint> Idx)>();

        foreach (ParsedSubMesh sub in meshes)
        {
            for (int i = 0; i < sub.Triangles.Count; i += stride)
            {
                var (v0, v1, v2, triExt) = sub.Triangles[i];
                if (v0 < 0 || v1 < 0 || v2 < 0 ||
                    v0 >= sub.Vertices.Count || v1 >= sub.Vertices.Count || v2 >= sub.Vertices.Count)
                    continue;

                Vec3 a = sub.Vertices[v0];
                Vec3 b = sub.Vertices[v1];
                Vec3 c = sub.Vertices[v2];

                int slot = triExt;
                if (sortedSwaps.Count > 0)
                {
                    // Use relative Z above mesh floor to assign Z-band slot cleanly
                    float triZ = MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) - minZ;
                    slot = sub.DefaultExtruder;
                    foreach (ThreeMfLayerSwapInfo sw in sortedSwaps)
                    {
                        if (triZ >= sw.TopZMm - 0.02f)
                            slot = sw.Extruder;
                    }
                }

                if (!buckets.TryGetValue(slot, out var bucket))
                {
                    bucket = (new List<float>(4096), new List<uint>(2048));
                    buckets[slot] = bucket;
                }

                uint baseVert = (uint)(bucket.Pos.Count / 3);
                // Normalize origin to (0, 0, 0) so Viewport3D centers it cleanly on the 250x250 bed!
                bucket.Pos.Add(a.X - minX); bucket.Pos.Add(a.Y - minY); bucket.Pos.Add(a.Z - minZ);
                bucket.Pos.Add(b.X - minX); bucket.Pos.Add(b.Y - minY); bucket.Pos.Add(b.Z - minZ);
                bucket.Pos.Add(c.X - minX); bucket.Pos.Add(c.Y - minY); bucket.Pos.Add(c.Z - minZ);

                bucket.Idx.Add(baseVert);
                bucket.Idx.Add(baseVert + 1);
                bucket.Idx.Add(baseVert + 2);
            }
        }

        var result = new List<PreviewMeshPartDto>(buckets.Count);
        foreach (var kvp in buckets.OrderBy(k => k.Key))
        {
            int slotNum = kvp.Key;
            float[] posArr = kvp.Value.Pos.ToArray();
            uint[] idxArr = kvp.Value.Idx.ToArray();

            string hex = slotLookup.TryGetValue(slotNum, out ThreeMfSlotInfo? info) ? info.HexColor : DefaultPalette[(slotNum - 1) % DefaultPalette.Length];
            string mat = info?.Material ?? "PLA";
            string name = info?.Name ?? $"Slot {slotNum}";

            result.Add(new PreviewMeshPartDto(
                slotNum,
                name,
                mat,
                hex,
                posArr.Length / 3,
                idxArr.Length / 3,
                Convert.ToBase64String(MemoryMarshal.AsBytes(posArr.AsSpan())),
                Convert.ToBase64String(MemoryMarshal.AsBytes(idxArr.AsSpan()))));
        }

        return result;
    }

    // ==================== Rewriting Helpers ====================

    private static string RewriteModelSettings(ZipArchiveEntry entry, Func<int, int> mapExtruder)
    {
        XDocument doc = XDocument.Load(entry.Open());
        var inv = CultureInfo.InvariantCulture;

        foreach (XElement meta in doc.Descendants("metadata"))
        {
            if (string.Equals(meta.Attribute("key")?.Value, "extruder", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(meta.Attribute("value")?.Value, out int oldExt))
            {
                meta.SetAttributeValue("value", mapExtruder(oldExt).ToString(inv));
            }
        }

        // Update filament_maps if present on plate
        foreach (XElement meta in doc.Descendants("metadata"))
        {
            if (string.Equals(meta.Attribute("key")?.Value, "filament_maps", StringComparison.OrdinalIgnoreCase))
            {
                meta.SetAttributeValue("value", "1 2 3 4");
            }
        }

        using var ms = new MemoryStream();
        using (var writer = XmlWriter.Create(ms, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
        {
            doc.WriteTo(writer);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static string RewriteProjectSettings(
        ZipArchiveEntry entry,
        Dictionary<int, ThreeMfRemapSlotMapping> targetSlots,
        Dictionary<int, ThreeMfRemapSlotMapping> mappingBySource)
    {
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        string text = reader.ReadToEnd();
        try
        {
            JsonNode? root = JsonNode.Parse(text);
            if (root is not JsonObject obj)
                return text;

            int maxTargetSlot = Math.Max(
                obj["filament_colour"] is JsonArray existingCols ? existingCols.Count : 0,
                targetSlots.Count > 0 ? targetSlots.Keys.Max() : 1);

            if (obj["filament_colour"] is JsonArray colArr)
            {
                while (colArr.Count < maxTargetSlot)
                    colArr.Add("#FFFFFF");

                foreach (var kvp in targetSlots)
                {
                    int idx = kvp.Key - 1;
                    if (idx >= 0 && idx < colArr.Count)
                        colArr[idx] = RgbColor.FromHex(kvp.Value.TargetHexColor, new RgbColor(255, 255, 255)).ToHex();
                }
            }

            if (obj["filament_type"] is JsonArray typeArr)
            {
                string defaultType = typeArr.Count > 0 ? (typeArr[0]?.GetValue<string>() ?? "PLA") : "PLA";
                while (typeArr.Count < maxTargetSlot)
                    typeArr.Add(defaultType);

                foreach (var kvp in targetSlots)
                {
                    int idx = kvp.Key - 1;
                    if (idx >= 0 && idx < typeArr.Count)
                    {
                        string slicerType = kvp.Value.TargetMaterial.StartsWith("PETG", StringComparison.OrdinalIgnoreCase) ? "PETG" : "PLA";
                        typeArr[idx] = slicerType;
                    }
                }
            }

            // Expand any other filament-length arrays cleanly if we expanded beyond original count
            string[] filamentArrayKeys =
            [
                "filament_settings_id", "filament_vendor", "filament_density",
                "filament_diameter", "filament_flow_ratio", "nozzle_temperature",
                "nozzle_temperature_initial_layer", "hot_plate_temp", "hot_plate_temp_initial_layer",
                "textured_plate_temp", "textured_plate_temp_initial_layer"
            ];
            foreach (string key in filamentArrayKeys)
            {
                if (obj[key] is JsonArray arr && arr.Count > 0)
                {
                    while (arr.Count < maxTargetSlot)
                    {
                        arr.Add(arr[0]?.DeepClone());
                    }
                }
            }

            return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }
        catch
        {
            return text;
        }
    }

    private static string RewriteSliceInfo(
        ZipArchiveEntry entry,
        Dictionary<int, ThreeMfRemapSlotMapping> targetSlots,
        Func<int, int> mapExtruder)
    {
        try
        {
            XDocument doc = XDocument.Load(entry.Open());
            foreach (XElement fil in doc.Descendants("filament"))
            {
                if (int.TryParse(fil.Attribute("id")?.Value, out int oldId))
                {
                    int newId = mapExtruder(oldId);
                    fil.SetAttributeValue("id", newId.ToString(CultureInfo.InvariantCulture));
                    if (targetSlots.TryGetValue(newId, out ThreeMfRemapSlotMapping? target))
                    {
                        fil.SetAttributeValue("color", RgbColor.FromHex(target.TargetHexColor).ToHex());
                        fil.SetAttributeValue("type", target.TargetMaterial.StartsWith("PETG", StringComparison.OrdinalIgnoreCase) ? "PETG" : "PLA");
                    }
                }
            }

            using var ms = new MemoryStream();
            using (var writer = XmlWriter.Create(ms, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
            {
                doc.WriteTo(writer);
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }
        catch
        {
            using var r = new StreamReader(entry.Open(), Encoding.UTF8);
            return r.ReadToEnd();
        }
    }

    private static void RewriteModelEntry(
        ZipArchive outZip,
        ZipArchiveEntry inEntry,
        Dictionary<int, ThreeMfRemapSlotMapping> mappingBySource,
        Func<int, int> mapExtruder,
        bool paintZLayers,
        int baseTargetExtruder,
        List<ThreeMfLayerSwapInfo> sortedSwaps)
    {
        var inv = CultureInfo.InvariantCulture;

        // First pass (only if paintZLayers): collect vertex Z coordinates per object so we can compute exact Z-band per triangle
        var vertexZByObject = new List<List<float>>();
        float minZ = float.MaxValue;
        if (paintZLayers)
        {
            using Stream s1 = inEntry.Open();
            using var r1 = XmlReader.Create(s1, new XmlReaderSettings { IgnoreWhitespace = true, IgnoreComments = true });
            List<float>? curZ = null;
            while (r1.Read())
            {
                if (r1.NodeType == XmlNodeType.Element)
                {
                    if (r1.LocalName == "mesh")
                    {
                        curZ = new List<float>(4096);
                        vertexZByObject.Add(curZ);
                    }
                    else if (r1.LocalName == "vertex" && curZ is not null)
                    {
                        float z = float.Parse(r1.GetAttribute("z") ?? "0", inv);
                        curZ.Add(z);
                        if (z < minZ) minZ = z;
                    }
                }
            }
            if (minZ == float.MaxValue) minZ = 0f;
        }

        // Streaming XML rewrite pass (fast even on 30+ MB MakerWorld .model files!)
        ZipArchiveEntry outEntry = outZip.CreateEntry(inEntry.FullName, CompressionLevel.Optimal);
        using Stream outStream = outEntry.Open();
        using Stream inStream = inEntry.Open();
        using var reader = XmlReader.Create(inStream, new XmlReaderSettings { IgnoreComments = false });
        using var writer = XmlWriter.Create(outStream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false });

        int baseIndex = 0;
        int meshIdx = -1;

        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.XmlDeclaration:
                    writer.WriteStartDocument();
                    break;

                case XmlNodeType.Element:
                {
                    bool isEmpty = reader.IsEmptyElement;
                    string localName = reader.LocalName;
                    if (localName == "mesh")
                        meshIdx++;

                    writer.WriteStartElement(reader.Prefix, localName, reader.NamespaceURI);

                    if (localName == "base")
                    {
                        baseIndex++;
                        string? nameAttr = reader.GetAttribute("name");
                        string? colorAttr = reader.GetAttribute("displaycolor");
                        if (mappingBySource.TryGetValue(baseIndex, out ThreeMfRemapSlotMapping? map))
                        {
                            nameAttr = $"Slot {map.TargetSlot} - [{map.TargetMaterial}] {map.TargetName}";
                            colorAttr = RgbColor.FromHex(map.TargetHexColor).ToHexWithAlpha();
                        }

                        if (reader.MoveToFirstAttribute())
                        {
                            do
                            {
                                if (reader.LocalName == "name")
                                    writer.WriteAttributeString(reader.Prefix, reader.LocalName, reader.NamespaceURI, nameAttr ?? reader.Value);
                                else if (reader.LocalName == "displaycolor")
                                    writer.WriteAttributeString(reader.Prefix, reader.LocalName, reader.NamespaceURI, colorAttr ?? reader.Value);
                                else
                                    writer.WriteAttributeString(reader.Prefix, reader.LocalName, reader.NamespaceURI, reader.Value);
                            } while (reader.MoveToNextAttribute());
                            reader.MoveToElement();
                        }
                    }
                    else if (localName == "triangle")
                    {
                        string? newPaintColor = null;
                        bool overridePaint = false;

                        if (paintZLayers && meshIdx >= 0 && meshIdx < vertexZByObject.Count)
                        {
                            var zs = vertexZByObject[meshIdx];
                            int v0 = int.Parse(reader.GetAttribute("v1") ?? "0", inv);
                            int v1 = int.Parse(reader.GetAttribute("v2") ?? "0", inv);
                            int v2 = int.Parse(reader.GetAttribute("v3") ?? "0", inv);
                            if (v0 >= 0 && v1 >= 0 && v2 >= 0 && v0 < zs.Count && v1 < zs.Count && v2 < zs.Count)
                            {
                                float triZ = MathF.Max(zs[v0], MathF.Max(zs[v1], zs[v2])) - minZ;
                                int targetSlot = baseTargetExtruder;
                                foreach (ThreeMfLayerSwapInfo sw in sortedSwaps)
                                {
                                    if (triZ >= sw.TopZMm - 0.02f)
                                        targetSlot = sw.Extruder;
                                }

                                overridePaint = true;
                                newPaintColor = targetSlot == baseTargetExtruder ? null : EncodePaintColorExtruder(targetSlot);
                            }
                        }

                        bool wrotePaintAttr = false;
                        if (reader.MoveToFirstAttribute())
                        {
                            do
                            {
                                if (reader.LocalName == "paint_color")
                                {
                                    wrotePaintAttr = true;
                                    if (overridePaint)
                                    {
                                        if (!string.IsNullOrEmpty(newPaintColor))
                                            writer.WriteAttributeString("paint_color", newPaintColor);
                                    }
                                    else
                                    {
                                        string remapped = RemapPaintColorAttribute(reader.Value, mapExtruder);
                                        if (!string.IsNullOrEmpty(remapped))
                                            writer.WriteAttributeString("paint_color", remapped);
                                    }
                                }
                                else
                                {
                                    writer.WriteAttributeString(reader.Prefix, reader.LocalName, reader.NamespaceURI, reader.Value);
                                }
                            } while (reader.MoveToNextAttribute());
                            reader.MoveToElement();
                        }

                        if (overridePaint && !wrotePaintAttr && !string.IsNullOrEmpty(newPaintColor))
                        {
                            writer.WriteAttributeString("paint_color", newPaintColor);
                        }
                    }
                    else
                    {
                        writer.WriteAttributes(reader, true);
                    }

                    if (isEmpty)
                        writer.WriteEndElement();
                    break;
                }

                case XmlNodeType.Text:
                    writer.WriteString(reader.Value);
                    break;

                case XmlNodeType.CDATA:
                    writer.WriteCData(reader.Value);
                    break;

                case XmlNodeType.Whitespace:
                case XmlNodeType.SignificantWhitespace:
                    writer.WriteWhitespace(reader.Value);
                    break;

                case XmlNodeType.EndElement:
                    writer.WriteFullEndElement();
                    break;
            }
        }
        writer.Flush();
    }

    private static string BuildCustomGcodePerLayerXml(List<ThreeMfLayerSwapInfo> swaps)
    {
        var inv = CultureInfo.InvariantCulture;
        using var ms = new MemoryStream();
        using (var writer = XmlWriter.Create(ms, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
        {
            writer.WriteStartDocument();
            writer.WriteStartElement("custom_gcodes_per_layer");
            writer.WriteStartElement("plate");

            writer.WriteStartElement("plate_info");
            writer.WriteAttributeString("id", "1");
            writer.WriteEndElement();

            foreach (ThreeMfLayerSwapInfo sw in swaps.OrderBy(s => s.TopZMm))
            {
                writer.WriteStartElement("layer");
                writer.WriteAttributeString("top_z", sw.TopZMm.ToString("0.####", inv));
                writer.WriteAttributeString("type", "2");
                writer.WriteAttributeString("extruder", Math.Clamp(sw.Extruder, 1, 4).ToString(inv));
                writer.WriteAttributeString("color", RgbColor.FromHex(sw.HexColor, new RgbColor(255, 255, 255)).ToHex());
                writer.WriteAttributeString("extra", "");
                writer.WriteAttributeString("gcode", "tool_change");
                writer.WriteEndElement();
            }

            writer.WriteStartElement("mode");
            writer.WriteAttributeString("value", "MultiAsSingle");
            writer.WriteEndElement();

            writer.WriteEndElement(); // </plate>
            writer.WriteEndElement(); // </custom_gcodes_per_layer>
            writer.WriteEndDocument();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    // ==================== Bambu/Orca paint_color Codec ====================

    public static string EncodePaintColorExtruder(int extruder) => extruder switch
    {
        1 => "4",
        2 => "8",
        >= 3 and <= 16 => $"{(extruder - 3):X}C",
        _ => "4"
    };

    public static int DecodePaintColorExtruder(string paintColor)
    {
        string s = paintColor.Trim().ToUpperInvariant();
        if (s == "4") return 1;
        if (s == "8") return 2;
        if (s.Length == 2 && s[1] == 'C' && int.TryParse(s[..1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int extOffset))
            return extOffset + 3;

        // Complex subdivided triangle: inspect dominant leaf nibble (fallback to 2)
        if (s.Contains('C')) return 3;
        if (s.Contains('8')) return 2;
        if (s.Contains('4')) return 1;
        return 0;
    }

    private static string RemapPaintColorAttribute(string paintColor, Func<int, int> mapExtruder)
    {
        string s = paintColor.Trim().ToUpperInvariant();
        if (s == "4") return EncodePaintColorExtruder(mapExtruder(1));
        if (s == "8") return EncodePaintColorExtruder(mapExtruder(2));
        if (s.Length == 2 && s[1] == 'C' && int.TryParse(s[..1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int extOffset))
            return EncodePaintColorExtruder(mapExtruder(extOffset + 3));
        return paintColor;
    }

    // ==================== Metadata Resolution Helpers ====================

    private static string ResolveSlotColor(
        int slot,
        List<string> projectColors,
        Dictionary<int, (string Hex, string Type)> sliceColors,
        List<ThreeMfLayerSwapInfo> layerSwaps,
        List<(string Name, string Hex)> baseMaterials)
    {
        if (slot - 1 >= 0 && slot - 1 < projectColors.Count)
            return projectColors[slot - 1];
        if (sliceColors.TryGetValue(slot, out var sc))
            return sc.Hex;
        ThreeMfLayerSwapInfo? swap = layerSwaps.FirstOrDefault(s => s.Extruder == slot);
        if (swap is not null)
            return swap.HexColor;
        if (slot - 1 >= 0 && slot - 1 < baseMaterials.Count)
            return baseMaterials[slot - 1].Hex;
        return DefaultPalette[(slot - 1) % DefaultPalette.Length];
    }

    private static string ResolveSlotMaterial(
        int slot,
        List<string> projectTypes,
        Dictionary<int, (string Hex, string Type)> sliceColors)
    {
        if (slot - 1 >= 0 && slot - 1 < projectTypes.Count)
            return projectTypes[slot - 1];
        if (sliceColors.TryGetValue(slot, out var sc))
            return sc.Type;
        return "PLA";
    }

    private static string ResolveSlotName(
        int slot,
        List<(string Name, string Hex)> baseMaterials,
        List<ThreeMfPartInfo> parts)
    {
        if (slot - 1 >= 0 && slot - 1 < baseMaterials.Count)
            return baseMaterials[slot - 1].Name;
        ThreeMfPartInfo? p = parts.FirstOrDefault(x => x.Extruder == slot);
        if (p is not null && parts.Count > 1)
            return p.Name;
        return $"Originali spalva #{slot}";
    }

    private static string BuildSlotUsageSummary(
        int slot,
        int baseExtruder,
        List<ThreeMfPartInfo> parts,
        List<ThreeMfLayerSwapInfo> layerSwaps,
        HashSet<int> paintedSlots)
    {
        var tags = new List<string>();
        int partCount = parts.Count(p => p.Extruder == slot);
        if (layerSwaps.Count > 0)
        {
            if (slot == baseExtruder)
                tags.Add($"Pagrindas (0.00–{layerSwaps.Min(s => s.TopZMm):0.##} mm)");
            foreach (ThreeMfLayerSwapInfo sw in layerSwaps.Where(s => s.Extruder == slot))
                tags.Add($"Nuo Z = {sw.TopZMm:0.##} mm");
        }
        else if (partCount > 0)
        {
            tags.Add(partCount == 1 ? "1 dalis" : $"{partCount} dalys");
        }

        if (paintedSlots.Contains(slot))
            tags.Add("Nuspalvinti plotai");

        return tags.Count > 0 ? string.Join(" · ", tags) : $"Slot {slot}";
    }

    private static string? ExtractThumbnailDataUrl(ZipArchive zip)
    {
        string[] candidates =
        [
            "Metadata/plate_1.png",
            "Metadata/thumbnail.png",
            "Auxiliaries/.thumbnails/thumbnail_3mf.png",
            "Auxiliaries/.thumbnails/thumbnail_middle.png"
        ];

        foreach (string path in candidates)
        {
            ZipArchiveEntry? entry = FindEntry(zip, path);
            if (entry is not null && entry.Length is > 0 and < 4_000_000)
            {
                using var ms = new MemoryStream();
                using Stream s = entry.Open();
                s.CopyTo(ms);
                return $"data:image/png;base64,{Convert.ToBase64String(ms.ToArray())}";
            }
        }
        return null;
    }

    private static int ReadMetaInt(XElement parent, string key, int fallback)
    {
        string? val = ReadMetaString(parent, key);
        return int.TryParse(val, out int parsed) ? parsed : fallback;
    }

    private static string? ReadMetaString(XElement parent, string key) =>
        parent.Elements("metadata")
            .FirstOrDefault(m => string.Equals(m.Attribute("key")?.Value, key, StringComparison.OrdinalIgnoreCase))
            ?.Attribute("value")?.Value;

    private static void WriteUtf8(ZipArchive zip, string path, string content)
    {
        ZipArchiveEntry entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
