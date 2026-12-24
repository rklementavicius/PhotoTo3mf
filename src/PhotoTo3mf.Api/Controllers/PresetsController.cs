using Microsoft.AspNetCore.Mvc;
using PhotoTo3mf.Application.Interfaces;

namespace PhotoTo3mf.Api.Controllers;

[ApiController]
[Route("api/presets")]
public sealed class PresetsController(IFilamentPresetService presetService) : ControllerBase
{
    [HttpGet("filaments")]
    public IActionResult GetFilaments() => Ok(presetService.GetPresets());

    [HttpGet("catalog")]
    public IActionResult GetCatalog() => Ok(presetService.GetCatalog());
}
