using PulseTrack.Application.DTOs;

namespace PulseTrack.Application.Abstractions;

public interface ILatencyAnomalyDetector
{
    LatencyAnomalyDto? EvaluateEndpoint(
        Guid endpointId,
        string endpointName,
        IReadOnlyList<double> chronologicalLatenciesMs,
        DateTime detectedAtUtc,
        double zScoreThreshold = 2.0,
        int minimumSampleCount = 5);

    AnomalySummaryDto DetectAnomalies(
        IEnumerable<EndpointLatencySeries> endpointSeries,
        double zScoreThreshold = 2.0,
        int minimumSampleCount = 5);
}

public interface ITelemetryAnomalyQueryService
{
    Task<AnomalySummaryDto> GetAnomaliesAsync(
        int windowHours = 24,
        double zThreshold = 2.0,
        CancellationToken cancellationToken = default);
}
