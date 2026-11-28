using PulseTrack.Domain.Enums;

namespace PulseTrack.Application.DTOs;

public sealed record CreateEndpointRequest(
    string Code,
    string Name,
    ProbeProtocol Protocol,
    string Target,
    int? Port = null,
    int? ExpectedStatusCode = 200,
    int TimeoutMs = 4000,
    int IntervalSeconds = 15,
    int DegradedThresholdMs = 350,
    int ConsecutiveFailureThreshold = 3,
    string EnvironmentTag = "Production",
    string RegionTag = "us-west-2");

public sealed record UpdateEndpointRequest(
    string Name,
    string Target,
    int? Port,
    int? ExpectedStatusCode,
    int TimeoutMs,
    int IntervalSeconds,
    int DegradedThresholdMs,
    int ConsecutiveFailureThreshold,
    string EnvironmentTag,
    string RegionTag,
    bool IsEnabled);

public sealed record MonitoredEndpointDto(
    Guid Id,
    string Code,
    string Name,
    string Protocol,
    string Target,
    int? Port,
    int? ExpectedStatusCode,
    int TimeoutMs,
    int IntervalSeconds,
    int DegradedThresholdMs,
    int ConsecutiveFailureThreshold,
    string EnvironmentTag,
    string RegionTag,
    bool IsEnabled,
    string CurrentHealthState,
    int ConsecutiveFailures,
    DateTime? LastProbedAtUtc,
    double? LastLatencyMs);

public sealed record LiveProbeEventDto(
    Guid EndpointId,
    string EndpointCode,
    string EndpointName,
    string Protocol,
    DateTime RecordedAtUtc,
    bool IsSuccess,
    int? StatusCode,
    double DnsLookupMs,
    double TcpConnectMs,
    double TtfbMs,
    double TotalLatencyMs,
    int ResponseBytes,
    string ErrorCategory,
    string? ErrorMessage,
    string HealthState,
    string WorkerNode);

public sealed record EndpointPercentileMetricsDto(
    Guid EndpointId,
    string Code,
    string Name,
    string Protocol,
    string EnvironmentTag,
    string CurrentHealthState,
    int TotalSamples,
    int SuccessCount,
    double AvailabilityPct,
    double AvgLatencyMs,
    double AvgTcpConnectMs,
    double P50LatencyMs,
    double P95LatencyMs,
    double P99LatencyMs,
    double MaxLatencyMs,
    double ApdexScore);

public sealed record TimeSeriesPointDto(
    DateTime BucketUtc,
    string Label,
    int SampleCount,
    double SuccessRatePct,
    double AvgLatencyMs,
    double P95LatencyMs,
    double AvgTcpConnectMs);

public sealed record IncidentDto(
    Guid Id,
    Guid EndpointId,
    string EndpointCode,
    string EndpointName,
    string Severity,
    string Status,
    string Title,
    string RootCauseSummary,
    int TriggeredByFailureCount,
    double? PeakLatencyMs,
    DateTime OpenedAtUtc,
    DateTime? AcknowledgedAtUtc,
    string? AcknowledgedBy,
    DateTime? ResolvedAtUtc);

public sealed record AcknowledgeIncidentRequest(string AcknowledgedBy);

public sealed record ResolveIncidentRequest(string? ResolutionNote);

public sealed record BatchIngestItemDto(
    Guid EndpointId,
    DateTime RecordedAtUtc,
    ProbeProtocol Protocol,
    bool IsSuccess,
    int? StatusCode,
    double DnsLookupMs,
    double TcpConnectMs,
    double TtfbMs,
    double TotalLatencyMs,
    int ResponseBytes,
    ProbeErrorCategory ErrorCategory,
    string? ErrorMessage,
    string WorkerNode);

public sealed record BatchIngestRequest(IReadOnlyList<BatchIngestItemDto> Samples);

public sealed record BatchIngestResultDto(int AcceptedCount, int PersistedCount, double DurationMs);

public sealed record IngestionChannelStatsDto(
    long TotalEnqueued,
    long TotalFlushed,
    long TotalBatches,
    long DroppedCount,
    int CurrentQueueDepth,
    double LastBatchDurationMs,
    DateTime? LastFlushedAtUtc);

public sealed record BatchFlushEventDto(
    int BatchSize,
    double FlushDurationMs,
    long TotalFlushed,
    int QueueDepth,
    DateTime FlushedAtUtc);

public sealed record TelemetryOverviewDto(
    int WindowMinutes,
    int TotalEndpoints,
    int HealthyCount,
    int DegradedCount,
    int DownCount,
    int ActiveIncidentsCount,
    double GlobalAvailabilityPct,
    double GlobalP50LatencyMs,
    double GlobalP95LatencyMs,
    double GlobalP99LatencyMs,
    long SamplesInWindow,
    IngestionChannelStatsDto IngestionStats,
    IReadOnlyList<EndpointPercentileMetricsDto> Endpoints,
    IReadOnlyList<TimeSeriesPointDto> LatencySeries);
