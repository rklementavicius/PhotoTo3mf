using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using PhotoTo3mf.Application.Interfaces;
using PhotoTo3mf.Domain.Models;

namespace PhotoTo3mf.Api.Controllers;

[ApiController]
[Route("api/remap")]
public sealed class RemapController(IThreeMfRemapperService remapper) : ControllerBase
{
    private const long MaxThreeMfBytes = 100 * 1024 * 1024; // 100 MB for high-poly MakerWorld .3mf files

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [HttpPost("inspect")]
    [RequestSizeLimit(MaxThreeMfBytes)]
    public async Task<IActionResult> Inspect([FromForm] IFormFile file)
    {
        byte[]? bytes = await ReadFileAsync(file);
        if (bytes is null)
            return BadRequest(new { error = "Pateikite galiojantį .3mf failą (iki 100 MB)." });

        var result = remapper.Inspect(bytes, file.FileName);
        return result.IsSuccess ? Ok(result.Value) : StatusCode(result.StatusCode, new { error = result.Error });
    }

    [HttpPost("apply")]
    [RequestSizeLimit(MaxThreeMfBytes)]
    public async Task<IActionResult> Apply([FromForm] IFormFile file, [FromForm] string? requestJson)
    {
        byte[]? bytes = await ReadFileAsync(file);
        if (bytes is null)
            return BadRequest(new { error = "Pateikite galiojantį .3mf failą (iki 100 MB)." });

        ThreeMfRemapRequest request;
        try
        {
            request = string.IsNullOrWhiteSpace(requestJson)
                ? new ThreeMfRemapRequest()
                : JsonSerializer.Deserialize<ThreeMfRemapRequest>(requestJson, JsonOpts) ?? new ThreeMfRemapRequest();
        }
        catch (JsonException ex)
        {
            return BadRequest(new { error = $"Neteisingi remap nustatymai (JSON): {ex.Message}" });
        }

        var result = remapper.ApplyRemap(bytes, file.FileName, request);
        if (!result.IsSuccess || result.Value is null)
            return StatusCode(result.StatusCode, new { error = result.Error });

        return File(result.Value.Content, "model/3mf", result.Value.FileName);
    }

    private static async Task<byte[]?> ReadFileAsync(IFormFile? file)
    {
        if (file is null || file.Length <= 0 || file.Length > MaxThreeMfBytes)
            return null;

        using var ms = new MemoryStream((int)file.Length);
        await file.CopyToAsync(ms);
        return ms.ToArray();
    }
}
