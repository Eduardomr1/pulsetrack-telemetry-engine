using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;

namespace PulseTrack.Application.Services;

public sealed class LatencyAnomalyDetector : ILatencyAnomalyDetector
{
    public const int DefaultMinimumSampleCount = 5;
    public const double DefaultWarningZScoreThreshold = 2.0;
    public const double CriticalZScoreThreshold = 3.0;
    private const double ZeroStdDevEpsilon = 1e-9;

    public LatencyAnomalyDto? EvaluateEndpoint(
        Guid endpointId,
        string endpointName,
        IReadOnlyList<double> chronologicalLatenciesMs,
        DateTime detectedAtUtc,
        double zScoreThreshold = DefaultWarningZScoreThreshold,
        int minimumSampleCount = DefaultMinimumSampleCount)
    {
        ArgumentNullException.ThrowIfNull(chronologicalLatenciesMs);

        var requiredSamples = Math.Max(2, minimumSampleCount);
        if (chronologicalLatenciesMs.Count < requiredSamples)
        {
            return null;
        }

        var latestLatency = chronologicalLatenciesMs[^1];
        var baselineCount = chronologicalLatenciesMs.Count - 1;

        var sum = 0.0;
        for (var i = 0; i < baselineCount; i++)
        {
            sum += chronologicalLatenciesMs[i];
        }

        var mean = sum / baselineCount;

        var varianceSum = 0.0;
        for (var i = 0; i < baselineCount; i++)
        {
            var delta = chronologicalLatenciesMs[i] - mean;
            varianceSum += delta * delta;
        }

        var stdDev = Math.Sqrt(varianceSum / baselineCount);

        double zScore;
        if (!double.IsFinite(stdDev) || stdDev <= ZeroStdDevEpsilon)
        {
            stdDev = 0.0;
            zScore = 0.0;
        }
        else
        {
            zScore = (latestLatency - mean) / stdDev;
            if (!double.IsFinite(zScore))
            {
                zScore = 0.0;
            }
        }

        var warningThreshold = double.IsFinite(zScoreThreshold) && zScoreThreshold > 0
            ? zScoreThreshold
            : DefaultWarningZScoreThreshold;
        var criticalThreshold = Math.Max(CriticalZScoreThreshold, warningThreshold);

        var severity = zScore >= criticalThreshold
            ? "Critical"
            : zScore >= warningThreshold
                ? "Warning"
                : "Normal";

        return new LatencyAnomalyDto(
            endpointId,
            endpointName,
            Math.Round(latestLatency, 2),
            Math.Round(mean, 2),
            Math.Round(stdDev, 2),
            Math.Round(zScore, 2),
            severity,
            chronologicalLatenciesMs.Count,
            DateTime.SpecifyKind(detectedAtUtc, DateTimeKind.Utc));
    }

    public AnomalySummaryDto DetectAnomalies(
        IEnumerable<EndpointLatencySeries> endpointSeries,
        double zScoreThreshold = DefaultWarningZScoreThreshold,
        int minimumSampleCount = DefaultMinimumSampleCount)
    {
        ArgumentNullException.ThrowIfNull(endpointSeries);

        var evaluated = 0;
        var anomalies = new List<LatencyAnomalyDto>();

        foreach (var series in endpointSeries)
        {
            var result = EvaluateEndpoint(
                series.EndpointId,
                series.EndpointName,
                series.LatencySamplesMs,
                series.LatestRecordedAtUtc,
                zScoreThreshold,
                minimumSampleCount);

            if (result is null)
            {
                continue;
            }

            evaluated++;
            if (!string.Equals(result.Severity, "Normal", StringComparison.Ordinal))
            {
                anomalies.Add(result);
            }
        }

        var ordered = anomalies
            .OrderByDescending(a => a.ZScore)
            .ThenBy(a => a.EndpointName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var warningCount = ordered.Count(a => a.Severity == "Warning");
        var criticalCount = ordered.Count(a => a.Severity == "Critical");

        return new AnomalySummaryDto(evaluated, warningCount, criticalCount, ordered);
    }
}
