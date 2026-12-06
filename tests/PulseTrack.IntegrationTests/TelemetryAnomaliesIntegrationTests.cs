using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Enums;
using PulseTrack.IntegrationTests.TestInfrastructure;
using Xunit;

namespace PulseTrack.IntegrationTests;

public sealed class TelemetryAnomaliesIntegrationTests(PulseTrackWebAppFactory factory)
    : IClassFixture<PulseTrackWebAppFactory>
{
    [Fact]
    public async Task GetAnomaliesEndpoint_EvaluatesSlidingWindowAndFlagsStatisticalLatencySpikes()
    {
        var client = factory.CreateClient();

        // 1. Baseline endpoint call succeeds with valid contract
        var initialResp = await client.GetAsync("/api/v1/telemetry/anomalies?windowHours=24&zThreshold=2.0");
        initialResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var initialSummary = await initialResp.Content.ReadFromJsonAsync<AnomalySummaryDto>();
        initialSummary.Should().NotBeNull();
        initialSummary!.Anomalies.Should().NotBeNull();

        // 2. Create a dedicated endpoint and ingest a stable baseline followed by a large latency spike
        var uniqueCode = $"ANOM-{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        var createResp = await client.PostAsJsonAsync("/api/v1/endpoints", new CreateEndpointRequest(
            uniqueCode,
            "Anomaly Probe Target",
            ProbeProtocol.Https,
            "https://localhost/health",
            null,
            200,
            4000,
            15,
            350,
            3,
            "Testing",
            "us-west-2"));
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<MonitoredEndpointDto>();
        created.Should().NotBeNull();

        var baseTime = DateTime.UtcNow.AddMinutes(-15);
        double[] latencies = [48, 50, 52, 49, 51, 50, 420];
        var batchSamples = latencies.Select((ms, index) => new BatchIngestItemDto(
            created!.Id,
            baseTime.AddMinutes(index),
            ProbeProtocol.Https,
            true,
            200,
            2.0,
            6.0,
            ms * 0.6,
            ms,
            256,
            ProbeErrorCategory.None,
            null,
            "integration-test-node")).ToList();

        var ingestResp = await client.PostAsJsonAsync("/api/v1/telemetry/batch", new BatchIngestRequest(batchSamples));
        ingestResp.StatusCode.Should().Be(HttpStatusCode.Accepted);

        // 3. Query anomaly endpoint and verify the spike is detected as Critical
        var anomalyResp = await client.GetAsync("/api/v1/telemetry/anomalies?windowHours=24&zThreshold=2.0");
        anomalyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var summary = await anomalyResp.Content.ReadFromJsonAsync<AnomalySummaryDto>();
        summary.Should().NotBeNull();
        summary!.EvaluatedEndpoints.Should().BeGreaterThanOrEqualTo(1);
        summary.CriticalCount.Should().BeGreaterThanOrEqualTo(1);

        var detected = summary.Anomalies.FirstOrDefault(a => a.EndpointId == created!.Id);
        detected.Should().NotBeNull();
        detected!.EndpointName.Should().Be("Anomaly Probe Target");
        detected.Severity.Should().Be("Critical");
        detected.LatestLatencyMs.Should().Be(420);
        detected.ZScore.Should().BeGreaterThanOrEqualTo(3.0);
        detected.SampleCount.Should().Be(7);
    }
}
