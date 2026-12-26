using Microsoft.AspNetCore.Mvc;
using PulseTrack.Api.Observability;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;
using PulseTrack.Application.Services;

namespace PulseTrack.Api.Controllers;

[ApiController]
[Route("api/v1/telemetry")]
public sealed class TelemetryController(
    ITelemetryAnalyticsService analyticsService,
    ITelemetryAnomalyQueryService anomalyQueryService,
    ITelemetryOrchestratorService orchestratorService,
    ITelemetryBroadcaster broadcaster,
    ITelemetryReportExporter reportExporter,
    PulseTrackMetrics metrics) : ControllerBase
{
    [HttpGet("overview")]
    [ProducesResponseType(typeof(TelemetryOverviewDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<TelemetryOverviewDto>> GetOverview(
        [FromQuery] int windowMinutes = 60,
        CancellationToken cancellationToken = default)
    {
        var overview = await analyticsService.GetOverviewAsync(windowMinutes, cancellationToken);
        return Ok(overview);
    }

    [HttpGet("anomalies")]
    [ProducesResponseType(typeof(AnomalySummaryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AnomalySummaryDto>> GetAnomalies(
        [FromQuery] int windowHours = 24,
        [FromQuery] double zThreshold = 2.0,
        CancellationToken cancellationToken = default)
    {
        var summary = await anomalyQueryService.GetAnomaliesAsync(windowHours, zThreshold, cancellationToken);
        metrics.RecordAnomaliesEvaluated(summary.EvaluatedEndpoints, summary.CriticalCount, summary.WarningCount);
        return Ok(summary);
    }

    [HttpGet("metrics")]
    [ProducesResponseType(typeof(IReadOnlyList<EndpointPercentileMetricsDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<EndpointPercentileMetricsDto>>> GetMetrics(
        [FromQuery] int windowMinutes = 60,
        [FromQuery] Guid? endpointId = null,
        CancellationToken cancellationToken = default)
    {
        var metrics = await analyticsService.GetEndpointMetricsAsync(windowMinutes, endpointId, cancellationToken);
        return Ok(metrics);
    }

    [HttpGet("export/csv")]
    [Produces("text/csv")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportMetricsCsv(
        [FromQuery] int windowMinutes = 60,
        [FromQuery] Guid? endpointId = null,
        CancellationToken cancellationToken = default)
    {
        var endpointMetrics = await analyticsService.GetEndpointMetricsAsync(windowMinutes, endpointId, cancellationToken);
        var bytes = reportExporter.ExportEndpointMetricsCsv(endpointMetrics);
        metrics.RecordCsvExport("telemetry");
        return File(bytes, "text/csv; charset=utf-8", $"pulsetrack-sla-metrics-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }

    [HttpGet("timeseries")]
    [ProducesResponseType(typeof(IReadOnlyList<TimeSeriesPointDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<TimeSeriesPointDto>>> GetTimeSeries(
        [FromQuery] Guid? endpointId = null,
        [FromQuery] int windowMinutes = 60,
        [FromQuery] int bucketMinutes = 5,
        CancellationToken cancellationToken = default)
    {
        var points = await analyticsService.GetLatencyTimeSeriesAsync(endpointId, windowMinutes, bucketMinutes, cancellationToken);
        return Ok(points);
    }

    [HttpGet("samples/recent")]
    [ProducesResponseType(typeof(IReadOnlyList<LiveProbeEventDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<LiveProbeEventDto>>> GetRecentSamples(
        [FromQuery] Guid? endpointId = null,
        [FromQuery] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var samples = await analyticsService.GetRecentSamplesAsync(endpointId, limit, cancellationToken);
        return Ok(samples);
    }

    [HttpPost("batch")]
    [ProducesResponseType(typeof(BatchIngestResultDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<BatchIngestResultDto>> IngestBatch(
        [FromBody] BatchIngestRequest request,
        CancellationToken cancellationToken)
    {
        var result = await orchestratorService.IngestExternalBatchAsync(request, cancellationToken);
        metrics.RecordBatchFlush(result.PersistedCount, result.DurationMs, succeeded: true);
        return Accepted(result);
    }

    [HttpPost("relay/sample")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> RelayLiveSample([FromBody] LiveProbeEventDto probeEvent, CancellationToken cancellationToken)
    {
        await broadcaster.BroadcastProbeSampleAsync(probeEvent, cancellationToken);
        return Accepted();
    }

    [HttpPost("relay/incident")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> RelayIncident([FromBody] IncidentDto incident, CancellationToken cancellationToken)
    {
        await broadcaster.BroadcastIncidentUpdateAsync(incident, cancellationToken);
        return Accepted();
    }
}
