using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR.Client;
using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Enums;
using PulseTrack.Infrastructure.Persistence;
using PulseTrack.IntegrationTests.TestInfrastructure;
using Xunit;

namespace PulseTrack.IntegrationTests;

public sealed class TelemetryApiAndSignalRIntegrationTests(PulseTrackWebAppFactory factory)
    : IClassFixture<PulseTrackWebAppFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task SignalRHub_ReceivesLiveProbeSample_WhenHttpEndpointIsProbed()
    {
        var client = factory.CreateClient();
        var receivedTcs = new TaskCompletionSource<LiveProbeEventDto>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var hubConnection = new HubConnectionBuilder()
            .WithUrl(new Uri(client.BaseAddress!, "/hubs/telemetry"), opts =>
            {
                opts.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .Build();

        hubConnection.On<LiveProbeEventDto>("ReceiveProbeSample", sample =>
        {
            receivedTcs.TrySetResult(sample);
        });

        await hubConnection.StartAsync();

        var probeResp = await client.PostAsync($"/api/v1/endpoints/{DatabaseSeeder.CoreApiId}/probe", null);
        probeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var probeResult = await probeResp.Content.ReadFromJsonAsync<LiveProbeEventDto>(JsonOptions);
        probeResult!.IsSuccess.Should().BeTrue();
        probeResult.StatusCode.Should().Be(200);

        var pushed = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        pushed.EndpointId.Should().Be(DatabaseSeeder.CoreApiId);
        pushed.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task TcpEndpoint_LiveProbe_FailureIncidentOpening_And_ManualLifecycle_WorkEndToEnd()
    {
        var client = factory.CreateClient();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var tcpPort = ((IPEndPoint)listener.LocalEndpoint).Port;

        // 1. Register live TCP socket endpoint
        var createReq = new CreateEndpointRequest(
            "TCP-INT-01",
            "Integration Loopback Socket",
            ProbeProtocol.Tcp,
            "127.0.0.1",
            Port: tcpPort,
            ExpectedStatusCode: null,
            TimeoutMs: 1500,
            IntervalSeconds: 10,
            DegradedThresholdMs: 500,
            ConsecutiveFailureThreshold: 2,
            EnvironmentTag: "Testing",
            RegionTag: "local");

        var createResp = await client.PostAsJsonAsync("/api/v1/endpoints", createReq, JsonOptions);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var endpoint = await createResp.Content.ReadFromJsonAsync<MonitoredEndpointDto>(JsonOptions);

        // 2. Probe while listener is open -> Healthy
        var okProbe = await client.PostAsync($"/api/v1/endpoints/{endpoint!.Id}/probe", null);
        okProbe.StatusCode.Should().Be(HttpStatusCode.OK);
        var okDto = await okProbe.Content.ReadFromJsonAsync<LiveProbeEventDto>(JsonOptions);
        okDto!.IsSuccess.Should().BeTrue();
        okDto.HealthState.Should().Be("Healthy");

        // 3. Stop listener & probe twice to trip ConsecutiveFailureThreshold=2 -> Down + Open Critical Incident
        listener.Stop();
        await client.PostAsync($"/api/v1/endpoints/{endpoint.Id}/probe", null);
        var secondFailResp = await client.PostAsync($"/api/v1/endpoints/{endpoint.Id}/probe", null);
        var failDto = await secondFailResp.Content.ReadFromJsonAsync<LiveProbeEventDto>(JsonOptions);
        failDto!.IsSuccess.Should().BeFalse();
        failDto.HealthState.Should().Be("Down");

        var incidents = await client.GetFromJsonAsync<List<IncidentDto>>($"/api/v1/incidents?endpointId={endpoint.Id}&status=Open", JsonOptions);
        incidents.Should().NotBeNullOrEmpty();
        var active = incidents!.First();
        active.Severity.Should().Be("Critical");

        // 4. Acknowledge & Resolve incident
        var ackResp = await client.PostAsJsonAsync($"/api/v1/incidents/{active.Id}/acknowledge", new AcknowledgeIncidentRequest("SRE Lead"), JsonOptions);
        ackResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var acked = await ackResp.Content.ReadFromJsonAsync<IncidentDto>(JsonOptions);
        acked!.Status.Should().Be("Acknowledged");

        var resolveResp = await client.PostAsJsonAsync($"/api/v1/incidents/{active.Id}/resolve", new ResolveIncidentRequest("Socket service restarted"), JsonOptions);
        resolveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var resolved = await resolveResp.Content.ReadFromJsonAsync<IncidentDto>(JsonOptions);
        resolved!.Status.Should().Be("Resolved");
    }

    [Fact]
    public async Task BatchIngestion_DapperPercentiles_And_Rfc7807ProblemDetails_WorkCorrectly()
    {
        var client = factory.CreateClient();
        var now = DateTime.UtcNow;

        // 1. Ingest a batch of 20 samples via POST /api/v1/telemetry/batch
        var items = Enumerable.Range(1, 20).Select(i => new BatchIngestItemDto(
            DatabaseSeeder.AuthApiId,
            now.AddSeconds(-i * 15),
            ProbeProtocol.Http,
            IsSuccess: i != 10,
            StatusCode: i == 10 ? 500 : 200,
            DnsLookupMs: 1.0,
            TcpConnectMs: 3.5,
            TtfbMs: 25.0 + i * 2.0,
            TotalLatencyMs: 30.0 + i * 3.0,
            ResponseBytes: 512,
            ErrorCategory: i == 10 ? ProbeErrorCategory.HttpStatusMismatch : ProbeErrorCategory.None,
            ErrorMessage: i == 10 ? "Simulated 500" : null,
            WorkerNode: "batch-test-worker")).ToList();

        var batchResp = await client.PostAsJsonAsync("/api/v1/telemetry/batch", new BatchIngestRequest(items), JsonOptions);
        batchResp.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var batchResult = await batchResp.Content.ReadFromJsonAsync<BatchIngestResultDto>(JsonOptions);
        batchResult!.PersistedCount.Should().Be(20);

        // 2. Verify Dapper overview & percentiles reflect ingested batch
        var overview = await client.GetFromJsonAsync<TelemetryOverviewDto>("/api/v1/telemetry/overview?windowMinutes=120", JsonOptions);
        overview.Should().NotBeNull();
        overview!.SamplesInWindow.Should().BeGreaterThanOrEqualTo(20);
        overview.GlobalP95LatencyMs.Should().BeGreaterThan(0);

        var authMetrics = overview.Endpoints.Single(e => e.EndpointId == DatabaseSeeder.AuthApiId);
        authMetrics.TotalSamples.Should().BeGreaterThanOrEqualTo(20);
        authMetrics.P95LatencyMs.Should().BeGreaterThan(authMetrics.P50LatencyMs);

        // 3. RFC 7807 ProblemDetails on validation error (400) & missing endpoint (404)
        var badResp = await client.PostAsJsonAsync("/api/v1/endpoints", new CreateEndpointRequest(
            "bad code", "x", ProbeProtocol.Tcp, "127.0.0.1", Port: null), JsonOptions);
        badResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        badResp.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        var missingResp = await client.GetAsync($"/api/v1/endpoints/{Guid.NewGuid()}");
        missingResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        missingResp.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = await missingResp.Content.ReadFromJsonAsync<ProblemDetails>(JsonOptions);
        problem!.Extensions["errorCode"]!.ToString().Should().Be("resource.not_found");
    }
}
