using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using PhotoTo3mf.Application.Interfaces;
using PhotoTo3mf.Domain.Models;

namespace PhotoTo3mf.Api.Controllers;

[ApiController]
[Route("api/convert")]
public sealed class ConversionController(IPhotoTo3mfPipeline pipeline) : ControllerBase
{
    private const long MaxUploadBytes = 25 * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [HttpPost("analyze")]
    [RequestSizeLimit(MaxUploadBytes)]
    public async Task<IActionResult> Analyze([FromForm] IFormFile file, [FromForm] int maxColors = 4)
    {
        byte[]? bytes = await ReadFileAsync(file);
        if (bytes is null)
            return BadRequest(new { error = "Pateikite galiojantį paveikslėlį (PNG, JPG, WebP, BMP)." });

        var result = pipeline.AnalyzeImage(bytes, maxColors);
        return result.IsSuccess ? Ok(result.Value) : StatusCode(result.StatusCode, new { error = result.Error });
    }

    [HttpPost("preview")]
    [RequestSizeLimit(MaxUploadBytes)]
    public async Task<IActionResult> Preview([FromForm] IFormFile file, [FromForm] string? settingsJson)
    {
        byte[]? bytes = await ReadFileAsync(file);
        if (bytes is null)
            return BadRequest(new { error = "Pateikite galiojantį paveikslėlį (PNG, JPG, WebP, BMP)." });

        if (!TryParseSettings(settingsJson, out ConversionSettings settings, out string? parseError))
            return BadRequest(new { error = parseError });

        var result = pipeline.GeneratePreview(bytes, settings);
        return result.IsSuccess ? Ok(result.Value) : StatusCode(result.StatusCode, new { error = result.Error });
    }

    [HttpPost("export-3mf")]
    [RequestSizeLimit(MaxUploadBytes)]
    public async Task<IActionResult> ExportThreeMf([FromForm] IFormFile file, [FromForm] string? settingsJson)
    {
        byte[]? bytes = await ReadFileAsync(file);
        if (bytes is null)
            return BadRequest(new { error = "Pateikite galiojantį paveikslėlį (PNG, JPG, WebP, BMP)." });

        if (!TryParseSettings(settingsJson, out ConversionSettings settings, out string? parseError))
            return BadRequest(new { error = parseError });

        var result = pipeline.ExportThreeMf(bytes, file.FileName, settings);
        if (!result.IsSuccess || result.Value is null)
            return StatusCode(result.StatusCode, new { error = result.Error });

        return File(result.Value.Content, "model/3mf", result.Value.FileName);
    }

    private static async Task<byte[]?> ReadFileAsync(IFormFile? file)
    {
        if (file is null || file.Length <= 0 || file.Length > MaxUploadBytes)
            return null;

        using var ms = new MemoryStream((int)file.Length);
        await file.CopyToAsync(ms);
        return ms.ToArray();
    }

    private static bool TryParseSettings(string? json, out ConversionSettings settings, out string? error)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            settings = new ConversionSettings();
            error = null;
            return true;
        }

        try
        {
            settings = JsonSerializer.Deserialize<ConversionSettings>(json, JsonOpts) ?? new ConversionSettings();
            error = null;
            return true;
        }
        catch (JsonException ex)
        {
            settings = new ConversionSettings();
            error = $"Neteisingi konvertavimo nustatymai (JSON): {ex.Message}";
            return false;
        }
    }
}
