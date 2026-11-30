using System.Diagnostics;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Entities;
using PulseTrack.Domain.Enums;
using PulseTrack.Domain.Exceptions;

namespace PulseTrack.Application.Services;

public interface IEndpointManagementService
{
    Task<IReadOnlyList<MonitoredEndpointDto>> GetAllAsync(bool? onlyEnabled = null, CancellationToken cancellationToken = default);
    Task<MonitoredEndpointDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<MonitoredEndpointDto> CreateAsync(CreateEndpointRequest request, CancellationToken cancellationToken = default);
    Task<MonitoredEndpointDto> UpdateAsync(Guid id, UpdateEndpointRequest request, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

public interface IIncidentService
{
    Task<IReadOnlyList<IncidentDto>> GetRecentAsync(string? status = null, Guid? endpointId = null, int limit = 50, CancellationToken cancellationToken = default);
    Task<IncidentDto> AcknowledgeAsync(Guid id, AcknowledgeIncidentRequest request, CancellationToken cancellationToken = default);
    Task<IncidentDto> ResolveAsync(Guid id, ResolveIncidentRequest request, CancellationToken cancellationToken = default);
}

public interface ITelemetryOrchestratorService
{
    Task<LiveProbeEventDto> ProbeEndpointNowAsync(Guid endpointId, string workerNode, bool persistImmediately = true, CancellationToken cancellationToken = default);
    Task<LiveProbeEventDto> ProcessExecutedSampleAsync(MonitoredEndpoint endpoint, ProbeSample sample, bool persistImmediately, CancellationToken cancellationToken = default);
    Task<BatchIngestResultDto> IngestExternalBatchAsync(BatchIngestRequest request, CancellationToken cancellationToken = default);
}

public sealed class EndpointManagementService(
    IMonitoredEndpointRepository repository,
    IUnitOfWork unitOfWork) : IEndpointManagementService
{
    public async Task<IReadOnlyList<MonitoredEndpointDto>> GetAllAsync(bool? onlyEnabled = null, CancellationToken cancellationToken = default)
    {
        var items = await repository.GetAllAsync(onlyEnabled, cancellationToken);
        return items.Select(MapDto).ToList();
    }

    public async Task<MonitoredEndpointDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await repository.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(MonitoredEndpoint), id);
        return MapDto(entity);
    }

    public async Task<MonitoredEndpointDto> CreateAsync(CreateEndpointRequest request, CancellationToken cancellationToken = default)
    {
        var existing = await repository.GetByCodeAsync(request.Code, cancellationToken);
        if (existing is not null)
        {
            throw new ConflictException("endpoint.code_exists", $"An endpoint with code '{request.Code}' already exists.");
        }

        var entity = new MonitoredEndpoint(
            request.Code,
            request.Name,
            request.Protocol,
            request.Target,
            request.Port,
            request.ExpectedStatusCode,
            request.TimeoutMs,
            request.IntervalSeconds,
            request.DegradedThresholdMs,
            request.ConsecutiveFailureThreshold,
            request.EnvironmentTag,
            request.RegionTag);

        await repository.AddAsync(entity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return MapDto(entity);
    }

    public async Task<MonitoredEndpointDto> UpdateAsync(Guid id, UpdateEndpointRequest request, CancellationToken cancellationToken = default)
    {
        var entity = await repository.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(MonitoredEndpoint), id);

        entity.UpdateConfiguration(
            request.Name,
            request.Target,
            request.Port,
            request.ExpectedStatusCode,
            request.TimeoutMs,
            request.IntervalSeconds,
            request.DegradedThresholdMs,
            request.ConsecutiveFailureThreshold,
            request.EnvironmentTag,
            request.RegionTag,
            request.IsEnabled);

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return MapDto(entity);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await repository.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(MonitoredEndpoint), id);

        repository.Remove(entity);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public static MonitoredEndpointDto MapDto(MonitoredEndpoint e) =>
        new(
            e.Id,
            e.Code,
            e.Name,
            e.Protocol.ToString(),
            e.Target,
            e.Port,
            e.ExpectedStatusCode,
            e.TimeoutMs,
            e.IntervalSeconds,
            e.DegradedThresholdMs,
            e.ConsecutiveFailureThreshold,
            e.EnvironmentTag,
            e.RegionTag,
            e.IsEnabled,
            e.CurrentHealthState.ToString(),
            e.ConsecutiveFailures,
            e.LastProbedAtUtc,
            e.LastLatencyMs);
}

public sealed class IncidentService(
    IIncidentRepository incidentRepository,
    ITelemetryBroadcaster broadcaster,
    IUnitOfWork unitOfWork) : IIncidentService
{
    public async Task<IReadOnlyList<IncidentDto>> GetRecentAsync(string? status = null, Guid? endpointId = null, int limit = 50, CancellationToken cancellationToken = default)
    {
        var items = await incidentRepository.GetRecentAsync(status, endpointId, Math.Clamp(limit, 1, 200), cancellationToken);
        return items.Select(MapIncident).ToList();
    }

    public async Task<IncidentDto> AcknowledgeAsync(Guid id, AcknowledgeIncidentRequest request, CancellationToken cancellationToken = default)
    {
        var incident = await incidentRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(TelemetryIncident), id);

        incident.Acknowledge(request.AcknowledgedBy);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var dto = MapIncident(incident);
        await broadcaster.BroadcastIncidentUpdateAsync(dto, cancellationToken);
        return dto;
    }

    public async Task<IncidentDto> ResolveAsync(Guid id, ResolveIncidentRequest request, CancellationToken cancellationToken = default)
    {
        var incident = await incidentRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(TelemetryIncident), id);

        incident.Resolve(request.ResolutionNote);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var dto = MapIncident(incident);
        await broadcaster.BroadcastIncidentUpdateAsync(dto, cancellationToken);
        return dto;
    }

    public static IncidentDto MapIncident(TelemetryIncident i) =>
        new(
            i.Id,
            i.EndpointId,
            i.Endpoint?.Code ?? "N/A",
            i.Endpoint?.Name ?? "Endpoint",
            i.Severity.ToString(),
            i.Status.ToString(),
            i.Title,
            i.RootCauseSummary,
            i.TriggeredByFailureCount,
            i.PeakLatencyMs,
            i.OpenedAtUtc,
            i.AcknowledgedAtUtc,
            i.AcknowledgedBy,
            i.ResolvedAtUtc);
}

public sealed class TelemetryOrchestratorService(
    IMonitoredEndpointRepository endpointRepository,
    IIncidentRepository incidentRepository,
    IMaintenanceService maintenanceService,
    IProbeExecutor probeExecutor,
    IProbeSampleStore sampleStore,
    ITelemetryIngestionChannel ingestionChannel,
    ITelemetryBroadcaster broadcaster,
    IAlertDispatcher alertDispatcher,
    IUnitOfWork unitOfWork) : ITelemetryOrchestratorService
{
    public async Task<LiveProbeEventDto> ProbeEndpointNowAsync(
        Guid endpointId,
        string workerNode,
        bool persistImmediately = true,
        CancellationToken cancellationToken = default)
    {
        var endpoint = await endpointRepository.GetByIdAsync(endpointId, cancellationToken)
            ?? throw new NotFoundException(nameof(MonitoredEndpoint), endpointId);

        var sample = await probeExecutor.ExecuteProbeAsync(endpoint, workerNode, cancellationToken);
        return await ProcessExecutedSampleAsync(endpoint, sample, persistImmediately, cancellationToken);
    }

    public async Task<LiveProbeEventDto> ProcessExecutedSampleAsync(
        MonitoredEndpoint endpoint,
        ProbeSample sample,
        bool persistImmediately,
        CancellationToken cancellationToken = default)
    {
        var transition = endpoint.RecordProbeOutcome(sample.IsSuccess, sample.TotalLatencyMs, sample.RecordedAtUtc);
        var isInMaintenance = await maintenanceService.IsEndpointInMaintenanceAsync(
            endpoint.Id,
            sample.RecordedAtUtc,
            cancellationToken);

        IncidentDto? incidentUpdate = null;
        string? alertEventType = null;

        if (!isInMaintenance && transition.ShouldOpenIncident)
        {
            var existingActive = await incidentRepository.GetActiveByEndpointIdAsync(endpoint.Id, cancellationToken);
            if (existingActive is null)
            {
                var severity = transition.SuggestedSeverity ?? IncidentSeverity.Critical;
                var title = severity == IncidentSeverity.Critical
                    ? $"Endpoint Down: {endpoint.Name} ({endpoint.Code})"
                    : $"Latency SLA Degradation on {endpoint.Name} ({endpoint.Code})";

                var summary = sample.IsSuccess
                    ? $"Observed {sample.TotalLatencyMs:F1} ms exceeding SLA threshold ({endpoint.DegradedThresholdMs} ms)."
                    : $"Consecutive failures ({endpoint.ConsecutiveFailures}/{endpoint.ConsecutiveFailureThreshold}): {sample.ErrorCategory} — {sample.ErrorMessage}";

                var incident = new TelemetryIncident(
                    endpoint.Id,
                    severity,
                    title,
                    summary,
                    Math.Max(1, endpoint.ConsecutiveFailures),
                    sample.TotalLatencyMs,
                    sample.RecordedAtUtc);

                await incidentRepository.AddAsync(incident, cancellationToken);
                incidentUpdate = new IncidentDto(
                    incident.Id, endpoint.Id, endpoint.Code, endpoint.Name,
                    incident.Severity.ToString(), incident.Status.ToString(),
                    incident.Title, incident.RootCauseSummary, incident.TriggeredByFailureCount,
                    incident.PeakLatencyMs, incident.OpenedAtUtc, null, null, null);
                alertEventType = AlertEventTypes.IncidentOpened;
            }
        }
        else if (transition.ShouldResolveActiveIncident)
        {
            var activeIncident = await incidentRepository.GetActiveByEndpointIdAsync(endpoint.Id, cancellationToken);
            if (activeIncident is not null)
            {
                activeIncident.Resolve($"Auto-recovered with healthy probe ({sample.TotalLatencyMs:F1} ms).", sample.RecordedAtUtc);
                incidentUpdate = IncidentService.MapIncident(activeIncident);
                if (!isInMaintenance)
                {
                    alertEventType = AlertEventTypes.IncidentResolved;
                }
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        if (persistImmediately)
        {
            var sw = Stopwatch.StartNew();
            await sampleStore.BulkInsertAsync([sample], cancellationToken);
            sw.Stop();
            ingestionChannel.RecordBatchFlushed(1, sw.Elapsed.TotalMilliseconds);
        }
        else
        {
            await ingestionChannel.EnqueueAsync(sample, cancellationToken);
        }

        var liveEvent = new LiveProbeEventDto(
            endpoint.Id,
            endpoint.Code,
            endpoint.Name,
            sample.Protocol.ToString(),
            sample.RecordedAtUtc,
            sample.IsSuccess,
            sample.StatusCode,
            sample.DnsLookupMs,
            sample.TcpConnectMs,
            sample.TtfbMs,
            sample.TotalLatencyMs,
            sample.ResponseBytes,
            sample.ErrorCategory.ToString(),
            sample.ErrorMessage,
            endpoint.CurrentHealthState.ToString(),
            sample.WorkerNode);

        await broadcaster.BroadcastProbeSampleAsync(liveEvent, cancellationToken);

        if (incidentUpdate is not null)
        {
            await broadcaster.BroadcastIncidentUpdateAsync(incidentUpdate, cancellationToken);
            if (alertEventType is not null)
            {
                await alertDispatcher.DispatchIncidentAlertAsync(incidentUpdate, alertEventType, cancellationToken);
            }
        }

        return liveEvent;
    }

    public async Task<BatchIngestResultDto> IngestExternalBatchAsync(BatchIngestRequest request, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var samples = request.Samples.Select(s => new ProbeSample(
            s.EndpointId,
            s.RecordedAtUtc,
            s.Protocol,
            s.IsSuccess,
            s.StatusCode,
            s.DnsLookupMs,
            s.TcpConnectMs,
            s.TtfbMs,
            s.TotalLatencyMs,
            s.ResponseBytes,
            s.ErrorCategory,
            s.ErrorMessage,
            s.WorkerNode)).ToList();

        var persisted = await sampleStore.BulkInsertAsync(samples, cancellationToken);
        sw.Stop();

        ingestionChannel.RecordBatchFlushed(persisted, sw.Elapsed.TotalMilliseconds);
        await broadcaster.BroadcastBatchFlushAsync(
            new BatchFlushEventDto(persisted, Math.Round(sw.Elapsed.TotalMilliseconds, 2), ingestionChannel.GetStats().TotalFlushed, ingestionChannel.GetStats().CurrentQueueDepth, DateTime.UtcNow),
            cancellationToken);

        return new BatchIngestResultDto(samples.Count, persisted, Math.Round(sw.Elapsed.TotalMilliseconds, 2));
    }
}
