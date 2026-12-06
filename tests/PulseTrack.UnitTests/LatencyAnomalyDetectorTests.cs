using FluentAssertions;
using PulseTrack.Application.DTOs;
using PulseTrack.Application.Services;
using Xunit;

namespace PulseTrack.UnitTests;

public sealed class LatencyAnomalyDetectorTests
{
    private readonly LatencyAnomalyDetector _detector = new();

    [Fact]
    public void EvaluateEndpoint_ReturnsNormal_WhenLatestLatencyIsWithinBaseline()
    {
        var endpointId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        // Historical: [100, 102, 98, 101, 99] -> mean = 100, popStdDev = sqrt(2) ~= 1.4142
        double[] samples = [100, 102, 98, 101, 99, 101];

        var result = _detector.EvaluateEndpoint(endpointId, "Core API", samples, now);

        result.Should().NotBeNull();
        result!.EndpointId.Should().Be(endpointId);
        result.EndpointName.Should().Be("Core API");
        result.BaselineMeanMs.Should().Be(100.0);
        result.BaselineStdDevMs.Should().Be(1.41);
        result.ZScore.Should().Be(0.71);
        result.Severity.Should().Be("Normal");
        result.SampleCount.Should().Be(6);
    }

    [Fact]
    public void EvaluateEndpoint_ReturnsWarning_WhenZScoreIsBetweenTwoAndThree()
    {
        var endpointId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        // Historical: [100, 102, 98, 101, 99] -> mean = 100, popStdDev = 1.4142
        // Latest = 103.5 -> z = 3.5 / 1.4142 = 2.47
        double[] samples = [100, 102, 98, 101, 99, 103.5];

        var result = _detector.EvaluateEndpoint(endpointId, "Auth Edge", samples, now);

        result.Should().NotBeNull();
        result!.Severity.Should().Be("Warning");
        result.ZScore.Should().BeGreaterThanOrEqualTo(2.0).And.BeLessThan(3.0);
    }

    [Fact]
    public void EvaluateEndpoint_ReturnsCritical_WhenZScoreMeetsOrExceedsThree()
    {
        var endpointId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        // Historical: [100, 102, 98, 101, 99] -> mean = 100, popStdDev = 1.4142
        // Latest = 110 -> z = 10 / 1.4142 = 7.07
        double[] samples = [100, 102, 98, 101, 99, 110];

        var result = _detector.EvaluateEndpoint(endpointId, "Payments Gateway", samples, now);

        result.Should().NotBeNull();
        result!.Severity.Should().Be("Critical");
        result.ZScore.Should().BeGreaterThanOrEqualTo(3.0);
    }

    [Fact]
    public void EvaluateEndpoint_HandlesZeroStdDevSafely_WithoutNaNOrInfinity()
    {
        var endpointId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        double[] constantSamples = [50, 50, 50, 50, 50, 120];

        var result = _detector.EvaluateEndpoint(endpointId, "Flat Baseline", constantSamples, now);

        result.Should().NotBeNull();
        result!.BaselineMeanMs.Should().Be(50.0);
        result.BaselineStdDevMs.Should().Be(0.0);
        result.ZScore.Should().Be(0.0);
        double.IsFinite(result.ZScore).Should().BeTrue();
        result.Severity.Should().Be("Normal");
    }

    [Fact]
    public void EvaluateEndpoint_ReturnsNull_WhenSampleCountIsBelowMinimum()
    {
        var endpointId = Guid.NewGuid();
        double[] tooFew = [40, 42, 41, 250];

        var result = _detector.EvaluateEndpoint(endpointId, "Cold Endpoint", tooFew, DateTime.UtcNow);

        result.Should().BeNull();
    }

    [Fact]
    public void DetectAnomalies_AggregatesCountsAndOrdersByZScoreDescending()
    {
        var now = DateTime.UtcNow;
        var series = new[]
        {
            new EndpointLatencySeries(Guid.NewGuid(), "Healthy Service", [50, 52, 48, 51, 49, 50], now),
            new EndpointLatencySeries(Guid.NewGuid(), "Warning Service", [100, 102, 98, 101, 99, 103.5], now),
            new EndpointLatencySeries(Guid.NewGuid(), "Critical Service", [100, 102, 98, 101, 99, 112], now),
            new EndpointLatencySeries(Guid.NewGuid(), "Insufficient Samples", [10, 20, 30], now)
        };

        var summary = _detector.DetectAnomalies(series, zScoreThreshold: 2.0);

        summary.EvaluatedEndpoints.Should().Be(3);
        summary.WarningCount.Should().Be(1);
        summary.CriticalCount.Should().Be(1);
        summary.Anomalies.Should().HaveCount(2);
        summary.Anomalies[0].EndpointName.Should().Be("Critical Service");
        summary.Anomalies[1].EndpointName.Should().Be("Warning Service");
    }
}
