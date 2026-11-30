using Microsoft.AspNetCore.Mvc;
using PulseTrack.Application.DTOs;
using PulseTrack.Application.Services;

namespace PulseTrack.Api.Controllers;

[ApiController]
[Route("api/v1/maintenance")]
public sealed class MaintenanceController(IMaintenanceService maintenanceService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<MaintenanceWindowDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<MaintenanceWindowDto>>> GetAll(
        [FromQuery] bool includePast = true,
        [FromQuery] bool includeCancelled = false,
        [FromQuery] Guid? endpointId = null,
        CancellationToken cancellationToken = default)
    {
        var windows = await maintenanceService.GetWindowsAsync(includePast, includeCancelled, endpointId, cancellationToken);
        return Ok(windows);
    }

    [HttpPost]
    [ProducesResponseType(typeof(MaintenanceWindowDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<MaintenanceWindowDto>> Create(
        [FromBody] CreateMaintenanceWindowRequest request,
        CancellationToken cancellationToken = default)
    {
        var created = await maintenanceService.CreateWindowAsync(request, cancellationToken);
        return Created($"/api/v1/maintenance/{created.Id}", created);
    }

    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType(typeof(MaintenanceWindowDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MaintenanceWindowDto>> Cancel(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var cancelled = await maintenanceService.CancelWindowAsync(id, cancellationToken);
        return Ok(cancelled);
    }
}
