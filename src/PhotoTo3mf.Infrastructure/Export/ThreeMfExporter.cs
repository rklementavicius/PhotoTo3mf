using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using PhotoTo3mf.Application.Interfaces;
using PhotoTo3mf.Domain.Enums;
using PhotoTo3mf.Domain.Models;

namespace PhotoTo3mf.Infrastructure.Export;

/// <summary>
/// Exports multi-color GeneratedModel into a BambuStudio / OrcaSlicer / Anycubic Slicer Next
/// compatible 3MF archive without overwriting the user's printer profile.
/// Includes:
/// - Standard 3MF basematerials + multi-component assembly in 3D/3dmodel.model
/// - BambuStudio:3mfVersion metadata so Anycubic Slicer Next / OrcaSlicer loads Metadata/model_settings.config
/// - Per-part extruder mappings (1..4) + plate/model_instance metadata so all colors show up
///   immediately in the Prepare viewport and Objects list and can be reassigned freely
/// - Metadata/custom_gcode_per_layer.xml for single-mesh HueForge tool changes
/// </summary>
public sealed class ThreeMfExporter : IThreeMfExporter
{
    private const string NsCore = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
    private const string NsMaterial = "http://schemas.microsoft.com/3dmanufacturing/material/2015/02";
    private const string NsBambu = "http://schemas.bambulab.com/package/2021";

    public byte[] ExportToThreeMf(GeneratedModel model, ConversionSettings settings)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteUtf8Entry(zip, "[Content_Types].xml", BuildContentTypesXml());
            WriteUtf8Entry(zip, "_rels/.rels", BuildRootRelsXml(model.Processed.ThumbnailPng.Length > 0));
            WriteXmlEntry(zip, "3D/3dmodel.model", writer => WriteModelXml(writer, model, settings), indent: false);
            WriteXmlEntry(zip, "Metadata/model_settings.config", writer => WriteModelSettingsConfigXml(writer, model), indent: true);

            if (settings.Mode == ConversionMode.HueForgeLayered && settings.HueForgeSingleMesh && model.Processed.SwapSchedule.Count > 1)
            {
                WriteXmlEntry(zip, "Metadata/custom_gcode_per_layer.xml", writer => WriteCustomGcodePerLayerXml(writer, model), indent: true);
            }

            if (model.Processed.ThumbnailPng.Length > 0)
            {
                ZipArchiveEntry thumbEntry = zip.CreateEntry("Metadata/thumbnail.png", CompressionLevel.NoCompression);
                using (Stream s = thumbEntry.Open())
                {
                    s.Write(model.Processed.ThumbnailPng, 0, model.Processed.ThumbnailPng.Length);
                }

                ZipArchiveEntry plateThumb = zip.CreateEntry("Metadata/plate_1.png", CompressionLevel.NoCompression);
                using (Stream s2 = plateThumb.Open())
                {
                    s2.Write(model.Processed.ThumbnailPng, 0, model.Processed.ThumbnailPng.Length);
                }
            }
        }

        return ms.ToArray();
    }

    private static string BuildContentTypesXml() =>
        """
        <?xml version="1.0" encoding="UTF-8"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
          <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml" />
          <Default Extension="model" ContentType="application/vnd.ms-package.3dmanufacturing-3dmodel+xml" />
          <Default Extension="config" ContentType="text/xml" />
          <Default Extension="xml" ContentType="text/xml" />
          <Default Extension="png" ContentType="image/png" />
        </Types>
        """;

    private static string BuildRootRelsXml(bool hasThumbnail)
    {
        string thumbRel = hasThumbnail
            ? "\n  <Relationship Target=\"/Metadata/thumbnail.png\" Id=\"rel-2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/thumbnail\" />"
            : "";

        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Target="/3D/3dmodel.model" Id="rel-1" Type="http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel" />{thumbRel}
            </Relationships>
            """;
    }

    private static void WriteModelXml(XmlWriter writer, GeneratedModel model, ConversionSettings settings)
    {
        var inv = CultureInfo.InvariantCulture;
        writer.WriteStartDocument();
        writer.WriteStartElement("model", NsCore);
        writer.WriteAttributeString("unit", "millimeter");
        writer.WriteAttributeString("xml", "lang", null, "en-US");
        writer.WriteAttributeString("xmlns", "m", null, NsMaterial);
        writer.WriteAttributeString("xmlns", "BambuStudio", null, NsBambu);

        // BambuStudio / OrcaSlicer / Anycubic Slicer Next metadata markers so Metadata/model_settings.config is loaded!
        WriteMetadata(writer, "Application", "BambuStudio-02.04.00.70");
        WriteMetadata(writer, "BambuStudio:3mfVersion", "1");
        WriteMetadata(writer, "Title", model.ModelName);
        WriteMetadata(writer, "Description", BuildSwapDescription(model, settings));
        if (model.Processed.ThumbnailPng.Length > 0)
        {
            WriteMetadata(writer, "Thumbnail_Middle", "/Metadata/plate_1.png");
        }

        writer.WriteStartElement("resources", NsCore);

        // 1. Base materials table (id="1") for 1..4 filament slots
        var slotToMatIndex = new Dictionary<int, int>();
        writer.WriteStartElement("basematerials", NsCore);
        writer.WriteAttributeString("id", "1");

        var distinctSlots = model.Processed.ResolvedFilaments
            .OrderBy(f => f.SlotIndex)
            .ToList();

        for (int i = 0; i < distinctSlots.Count; i++)
        {
            FilamentSlot f = distinctSlots[i];
            slotToMatIndex[f.SlotIndex] = i;
            RgbColor rgb = RgbColor.FromHex(f.HexColor);

            writer.WriteStartElement("base", NsCore);
            writer.WriteAttributeString("name", $"Slot {f.SlotIndex} - [{f.Material}] {f.Name}");
            writer.WriteAttributeString("displaycolor", rgb.ToHexWithAlpha());
            writer.WriteEndElement();
        }
        writer.WriteEndElement(); // </basematerials>

        // 2. Individual watertight mesh objects (id = 2, 3, 4, ...)
        for (int pIdx = 0; pIdx < model.Parts.Count; pIdx++)
        {
            TriangleMesh part = model.Parts[pIdx];
            int objId = pIdx + 2;
            int matIdx = slotToMatIndex.TryGetValue(part.SlotIndex, out int mapped) ? mapped : 0;
            string matIdxStr = matIdx.ToString(inv);

            writer.WriteStartElement("object", NsCore);
            writer.WriteAttributeString("id", objId.ToString(inv));
            writer.WriteAttributeString("name", part.Name);
            writer.WriteAttributeString("type", "model");
            writer.WriteAttributeString("pid", "1");
            writer.WriteAttributeString("pindex", matIdxStr);

            writer.WriteStartElement("mesh", NsCore);

            writer.WriteStartElement("vertices", NsCore);
            foreach (Vec3 v in part.Vertices)
            {
                writer.WriteStartElement("vertex", NsCore);
                writer.WriteAttributeString("x", v.X.ToString("0.####", inv));
                writer.WriteAttributeString("y", v.Y.ToString("0.####", inv));
                writer.WriteAttributeString("z", v.Z.ToString("0.####", inv));
                writer.WriteEndElement();
            }
            writer.WriteEndElement(); // </vertices>

            writer.WriteStartElement("triangles", NsCore);
            foreach (Tri t in part.Triangles)
            {
                writer.WriteStartElement("triangle", NsCore);
                writer.WriteAttributeString("v1", t.V0.ToString(inv));
                writer.WriteAttributeString("v2", t.V1.ToString(inv));
                writer.WriteAttributeString("v3", t.V2.ToString(inv));
                writer.WriteAttributeString("pid", "1");
                writer.WriteAttributeString("p1", matIdxStr);
                writer.WriteEndElement();
            }
            writer.WriteEndElement(); // </triangles>

            writer.WriteEndElement(); // </mesh>
            writer.WriteEndElement(); // </object>
        }

        // 3. Parent assembly object (id="100") keeping all color parts locked in exact alignment
        const int assemblyId = 100;
        writer.WriteStartElement("object", NsCore);
        writer.WriteAttributeString("id", assemblyId.ToString(inv));
        writer.WriteAttributeString("name", model.ModelName);
        writer.WriteAttributeString("type", "model");

        writer.WriteStartElement("components", NsCore);
        for (int pIdx = 0; pIdx < model.Parts.Count; pIdx++)
        {
            writer.WriteStartElement("component", NsCore);
            writer.WriteAttributeString("objectid", (pIdx + 2).ToString(inv));
            writer.WriteAttributeString("transform", "1 0 0 0 1 0 0 0 1 0 0 0");
            writer.WriteEndElement();
        }
        writer.WriteEndElement(); // </components>
        writer.WriteEndElement(); // </object>

        writer.WriteEndElement(); // </resources>

        // 4. Build plate item centered on a 250x250 mm build plate
        float tx = MathF.Round(125f - model.Processed.WidthMm * 0.5f, 3);
        float ty = MathF.Round(125f - model.Processed.HeightMm * 0.5f, 3);
        string buildTransform = $"1 0 0 0 1 0 0 0 1 {tx.ToString("0.###", inv)} {ty.ToString("0.###", inv)} 0";

        writer.WriteStartElement("build", NsCore);
        writer.WriteStartElement("item", NsCore);
        writer.WriteAttributeString("objectid", assemblyId.ToString(inv));
        writer.WriteAttributeString("transform", buildTransform);
        writer.WriteAttributeString("printable", "1");
        writer.WriteEndElement();
        writer.WriteEndElement(); // </build>

        writer.WriteEndElement(); // </model>
        writer.WriteEndDocument();
    }

    private static void WriteModelSettingsConfigXml(XmlWriter writer, GeneratedModel model)
    {
        var inv = CultureInfo.InvariantCulture;
        writer.WriteStartDocument();
        writer.WriteStartElement("config");

        writer.WriteStartElement("object");
        writer.WriteAttributeString("id", "100");
        WriteConfigMeta(writer, "name", model.ModelName);
        int defaultExtruder = model.Parts.Count > 0 ? Math.Clamp(model.Parts[0].SlotIndex, 1, 4) : 1;
        WriteConfigMeta(writer, "extruder", defaultExtruder.ToString(inv));

        writer.WriteStartElement("metadata");
        writer.WriteAttributeString("face_count", model.TotalTriangles.ToString(inv));
        writer.WriteEndElement();

        for (int pIdx = 0; pIdx < model.Parts.Count; pIdx++)
        {
            TriangleMesh part = model.Parts[pIdx];
            writer.WriteStartElement("part");
            writer.WriteAttributeString("id", (pIdx + 2).ToString(inv));
            writer.WriteAttributeString("subtype", "normal_part");
            WriteConfigMeta(writer, "name", part.Name);
            WriteConfigMeta(writer, "extruder", Math.Clamp(part.SlotIndex, 1, 4).ToString(inv));
            WriteConfigMeta(writer, "matrix", "1 0 0 0 0 1 0 0 0 0 1 0 0 0 0 1");
            WriteConfigMeta(writer, "source_object_id", "0");
            WriteConfigMeta(writer, "source_volume_id", pIdx.ToString(inv));
            WriteConfigMeta(writer, "source_offset_x", "0");
            WriteConfigMeta(writer, "source_offset_y", "0");
            WriteConfigMeta(writer, "source_offset_z", "0");

            writer.WriteStartElement("mesh_stat");
            writer.WriteAttributeString("face_count", part.Triangles.Count.ToString(inv));
            writer.WriteAttributeString("edges_fixed", "0");
            writer.WriteAttributeString("degenerate_facets", "0");
            writer.WriteAttributeString("facets_removed", "0");
            writer.WriteAttributeString("facets_reversed", "0");
            writer.WriteAttributeString("backwards_edges", "0");
            writer.WriteEndElement();

            writer.WriteEndElement(); // </part>
        }

        writer.WriteEndElement(); // </object>

        // Plate & instance binding required by BambuStudio / OrcaSlicer / Anycubic Slicer Next
        writer.WriteStartElement("plate");
        WriteConfigMeta(writer, "plater_id", "1");
        WriteConfigMeta(writer, "plater_name", "");
        WriteConfigMeta(writer, "locked", "false");
        if (model.Processed.ThumbnailPng.Length > 0)
        {
            WriteConfigMeta(writer, "thumbnail_file", "Metadata/plate_1.png");
        }

        writer.WriteStartElement("model_instance");
        WriteConfigMeta(writer, "object_id", "100");
        WriteConfigMeta(writer, "instance_id", "0");
        WriteConfigMeta(writer, "identify_id", "100");
        writer.WriteEndElement(); // </model_instance>

        writer.WriteEndElement(); // </plate>

        float cx = MathF.Round(125f - model.Processed.WidthMm * 0.5f, 3);
        float cy = MathF.Round(125f - model.Processed.HeightMm * 0.5f, 3);
        writer.WriteStartElement("assemble");
        writer.WriteStartElement("assemble_item");
        writer.WriteAttributeString("object_id", "100");
        writer.WriteAttributeString("instance_id", "0");
        writer.WriteAttributeString("transform", $"1 0 0 0 1 0 0 0 1 {cx.ToString("0.###", inv)} {cy.ToString("0.###", inv)} 0");
        writer.WriteAttributeString("offset", "0 0 0");
        writer.WriteEndElement();
        writer.WriteEndElement(); // </assemble>

        writer.WriteEndElement(); // </config>
        writer.WriteEndDocument();
    }

    private static void WriteCustomGcodePerLayerXml(XmlWriter writer, GeneratedModel model)
    {
        var inv = CultureInfo.InvariantCulture;
        writer.WriteStartDocument();
        writer.WriteStartElement("custom_gcodes_per_layer");
        writer.WriteStartElement("plate");

        writer.WriteStartElement("plate_info");
        writer.WriteAttributeString("id", "1");
        writer.WriteEndElement();

        // Skip slot 0 (base filament from Z=0), emit tool_change for each subsequent Z-swap
        foreach (SwapInstruction swap in model.Processed.SwapSchedule.Skip(1))
        {
            writer.WriteStartElement("layer");
            writer.WriteAttributeString("top_z", swap.StartHeightMm.ToString("0.####", inv));
            writer.WriteAttributeString("type", "2");
            writer.WriteAttributeString("extruder", Math.Clamp(swap.SlotIndex, 1, 4).ToString(inv));
            writer.WriteAttributeString("color", swap.HexColor);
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

    private static void WriteXmlEntry(ZipArchive zip, string path, Action<XmlWriter> writeAction, bool indent)
    {
        ZipArchiveEntry entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using Stream stream = entry.Open();
        var xmlSettings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = indent,
            OmitXmlDeclaration = false
        };
        using var writer = XmlWriter.Create(stream, xmlSettings);
        writeAction(writer);
        writer.Flush();
    }

    private static void WriteMetadata(XmlWriter writer, string name, string value)
    {
        writer.WriteStartElement("metadata", NsCore);
        writer.WriteAttributeString("name", name);
        writer.WriteString(value);
        writer.WriteEndElement();
    }

    private static void WriteConfigMeta(XmlWriter writer, string key, string value)
    {
        writer.WriteStartElement("metadata");
        writer.WriteAttributeString("key", key);
        writer.WriteAttributeString("value", value);
        writer.WriteEndElement();
    }

    private static string BuildSwapDescription(GeneratedModel model, ConversionSettings settings)
    {
        var lines = new List<string>
        {
            $"Mode: {settings.Mode} | Size: {model.Processed.WidthMm:0.#}x{model.Processed.HeightMm:0.#}x{model.Processed.TotalHeightMm:0.##}mm | Layer: {settings.LayerHeightMm:0.##}mm"
        };

        foreach (SwapInstruction s in model.Processed.SwapSchedule)
        {
            lines.Add($"Slot {s.SlotIndex} ([{s.Material}] {s.FilamentName} {s.HexColor}): Layer {s.StartLayer} ({s.StartHeightMm:0.##}-{s.EndHeightMm:0.##}mm)");
        }

        return string.Join(" ; ", lines);
    }

    private static void WriteUtf8Entry(ZipArchive zip, string path, string content)
    {
        ZipArchiveEntry entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }
}
