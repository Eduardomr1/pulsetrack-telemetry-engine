namespace PulseTrack.Application.DTOs;

public sealed record EndpointLatencySeries(
    Guid EndpointId,
    string EndpointName,
    IReadOnlyList<double> LatencySamplesMs,
    DateTime LatestRecordedAtUtc);

public sealed record LatencyAnomalyDto(
    Guid EndpointId,
    string EndpointName,
    double LatestLatencyMs,
    double BaselineMeanMs,
    double BaselineStdDevMs,
    double ZScore,
    string Severity,
    int SampleCount,
    DateTime DetectedAtUtc);

public sealed record AnomalySummaryDto(
    int EvaluatedEndpoints,
    int WarningCount,
    int CriticalCount,
    IReadOnlyList<LatencyAnomalyDto> Anomalies);
