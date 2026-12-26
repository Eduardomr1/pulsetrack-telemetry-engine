using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Enums;
using PulseTrack.IntegrationTests.TestInfrastructure;
using Xunit;

namespace PulseTrack.IntegrationTests;

public sealed class ObservabilityMetricsIntegrationTests(PulseTrackWebAppFactory factory)
    : IClassFixture<PulseTrackWebAppFactory>
{
    [Fact]
    public async Task GetMetricsEndpoint_ReturnsPrometheusExpositionWithPulseTrackCustomCounters()
    {
        var client = factory.CreateClient();

        // Trigger API routes so custom PulseTrack.Telemetry counters record observations
        var anomaliesResp = await client.GetAsync("/api/v1/telemetry/anomalies?windowHours=24&zThreshold=2.0");
        anomaliesResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var telemetryCsvResp = await client.GetAsync("/api/v1/telemetry/export/csv?windowMinutes=60");
        telemetryCsvResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var incidentsCsvResp = await client.GetAsync("/api/v1/incidents/export/csv");
        incidentsCsvResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Scrape Prometheus /metrics endpoint
        var metricsResp = await client.GetAsync("/metrics");
        metricsResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var payload = await metricsResp.Content.ReadAsStringAsync();
        payload.Should().Contain("# TYPE ");
        payload.Should().Contain("pulsetrack_api_requests_total");
        payload.Should().Contain("pulsetrack_anomalies_evaluated_total");
        payload.Should().Contain("pulsetrack_csv_exports_total");
    }

    [Fact]
    public async Task GetRootEndpoint_AdvertisesMetricsPath()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("/metrics");
    }

    [Fact]
    public async Task GetMetricsEndpoint_ExposesIngestionChannelBackpressureAndBatchFlushMetrics()
    {
        var client = factory.CreateClient();

        var endpoints = await client.GetFromJsonAsync<List<MonitoredEndpointDto>>("/api/v1/endpoints");
        endpoints.Should().NotBeNullOrEmpty();

        var batchRequest = new BatchIngestRequest(
        [
            new BatchIngestItemDto(
                endpoints![0].Id,
                DateTime.UtcNow,
                ProbeProtocol.Https,
                IsSuccess: true,
                StatusCode: 200,
                DnsLookupMs: 4.1,
                TcpConnectMs: 11.2,
                TtfbMs: 32.5,
                TotalLatencyMs: 47.8,
                ResponseBytes: 512,
                ProbeErrorCategory.None,
                ErrorMessage: null,
                WorkerNode: "test-backpressure-worker")
        ]);

        var ingestResp = await client.PostAsJsonAsync("/api/v1/telemetry/batch", batchRequest);
        ingestResp.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var metricsResp = await client.GetAsync("/metrics");
        metricsResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var payload = await metricsResp.Content.ReadAsStringAsync();
        payload.Should().Contain("pulsetrack_channel_depth");
        payload.Should().Contain("pulsetrack_channel_dropped_total");
        payload.Should().Contain("pulsetrack_channel_flushed_samples_total");
        payload.Should().Contain("pulsetrack_batch_flush_duration_ms");
    }
}
