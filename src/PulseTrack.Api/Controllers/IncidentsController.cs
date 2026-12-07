using Microsoft.AspNetCore.Mvc;
using PulseTrack.Api.Observability;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;
using PulseTrack.Application.Services;

namespace PulseTrack.Api.Controllers;

[ApiController]
[Route("api/v1/incidents")]
public sealed class IncidentsController(
    IIncidentService incidentService,
    ITelemetryReportExporter reportExporter,
    PulseTrackMetrics metrics) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<IncidentDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<IncidentDto>>> GetIncidents(
        [FromQuery] string? status = null,
        [FromQuery] Guid? endpointId = null,
        [FromQuery] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var items = await incidentService.GetRecentAsync(status, endpointId, limit, cancellationToken);
        return Ok(items);
    }

    [HttpPost("{id:guid}/acknowledge")]
    [ProducesResponseType(typeof(IncidentDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<IncidentDto>> Acknowledge(
        Guid id,
        [FromBody] AcknowledgeIncidentRequest request,
        CancellationToken cancellationToken)
    {
        var updated = await incidentService.AcknowledgeAsync(id, request, cancellationToken);
        return Ok(updated);
    }

    [HttpPost("{id:guid}/resolve")]
    [ProducesResponseType(typeof(IncidentDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<IncidentDto>> Resolve(
        Guid id,
        [FromBody] ResolveIncidentRequest request,
        CancellationToken cancellationToken)
    {
        var updated = await incidentService.ResolveAsync(id, request, cancellationToken);
        return Ok(updated);
    }

    [HttpGet("export/csv")]
    [Produces("text/csv")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportIncidentsCsv(
        [FromQuery] string? status = null,
        [FromQuery] Guid? endpointId = null,
        [FromQuery] int limit = 200,
        CancellationToken cancellationToken = default)
    {
        var items = await incidentService.GetRecentAsync(status, endpointId, limit, cancellationToken);
        var bytes = reportExporter.ExportIncidentsCsv(items);
        metrics.RecordCsvExport("incidents");
        return File(bytes, "text/csv; charset=utf-8", $"pulsetrack-incidents-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }
}

/// <summary>
/// Built-in deterministic probe target for self-monitoring and chaos/latency testing.
/// </summary>
[ApiController]
[Route("api/v1/diagnostics")]
public sealed class DiagnosticsController : ControllerBase
{
    [HttpGet("ping")]
    public async Task<IActionResult> Ping(
        [FromQuery] string service = "core-gateway",
        [FromQuery] int jitterMs = 15,
        [FromQuery] int status = 200,
        CancellationToken cancellationToken = default)
    {
        var boundedJitter = Math.Clamp(jitterMs, 0, 2000);
        if (boundedJitter > 0)
        {
            await Task.Delay(Random.Shared.Next(2, boundedJitter + 2), cancellationToken);
        }

        var statusCode = Math.Clamp(status, 200, 599);
        return StatusCode(statusCode, new
        {
            service,
            status = statusCode < 400 ? "ok" : "degraded",
            serverTimeUtc = DateTime.UtcNow
        });
    }
}
