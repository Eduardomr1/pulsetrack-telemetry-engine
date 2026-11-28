using Microsoft.AspNetCore.Mvc;
using PulseTrack.Application.DTOs;
using PulseTrack.Application.Services;

namespace PulseTrack.Api.Controllers;

[ApiController]
[Route("api/v1/endpoints")]
public sealed class EndpointsController(
    IEndpointManagementService endpointService,
    ITelemetryOrchestratorService orchestratorService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<MonitoredEndpointDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<MonitoredEndpointDto>>> GetAll(
        [FromQuery] bool? onlyEnabled,
        CancellationToken cancellationToken)
    {
        var items = await endpointService.GetAllAsync(onlyEnabled, cancellationToken);
        return Ok(items);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(MonitoredEndpointDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MonitoredEndpointDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var item = await endpointService.GetByIdAsync(id, cancellationToken);
        return Ok(item);
    }

    [HttpPost]
    [ProducesResponseType(typeof(MonitoredEndpointDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<MonitoredEndpointDto>> Create(
        [FromBody] CreateEndpointRequest request,
        CancellationToken cancellationToken)
    {
        var created = await endpointService.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(MonitoredEndpointDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<MonitoredEndpointDto>> Update(
        Guid id,
        [FromBody] UpdateEndpointRequest request,
        CancellationToken cancellationToken)
    {
        var updated = await endpointService.UpdateAsync(id, request, cancellationToken);
        return Ok(updated);
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await endpointService.DeleteAsync(id, cancellationToken);
        return NoContent();
    }

    [HttpPost("{id:guid}/probe")]
    [ProducesResponseType(typeof(LiveProbeEventDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<LiveProbeEventDto>> ProbeNow(Guid id, CancellationToken cancellationToken)
    {
        var result = await orchestratorService.ProbeEndpointNowAsync(id, "on-demand-api", persistImmediately: true, cancellationToken);
        return Ok(result);
    }
}
