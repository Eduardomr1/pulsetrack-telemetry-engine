using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Enums;
using PulseTrack.Infrastructure.Persistence;
using PulseTrack.IntegrationTests.TestInfrastructure;
using Xunit;

namespace PulseTrack.IntegrationTests;

public sealed class SloAndMaintenanceIntegrationTests(PulseTrackWebAppFactory factory)
    : IClassFixture<PulseTrackWebAppFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task SloStatus_AndPolicyUpsert_EvaluateErrorBudgetAndRejectInvalidTargets()
    {
        var client = factory.CreateClient();

        // 1. Seeded SLO policies are returned by GET /api/v1/slo/status
        var initialStatuses = await client.GetFromJsonAsync<List<SloComplianceStatusDto>>("/api/v1/slo/status", JsonOptions);
        initialStatuses.Should().NotBeNull();
        initialStatuses!.Count.Should().BeGreaterThanOrEqualTo(5);

        var coreSlo = initialStatuses.Single(s => s.EndpointId == DatabaseSeeder.CoreApiId);
        coreSlo.TargetAvailabilityPct.Should().Be(99.9);
        coreSlo.WindowDays.Should().Be(30);
        coreSlo.ErrorBudgetMinutes.Should().Be(43.2);
        coreSlo.AvailabilitySloMet.Should().BeTrue();
        coreSlo.ComplianceState.Should().Be("Compliant");

        // 2. Invalid SLO availability target (<= 90%) fails FluentValidation with RFC 7807 400 BadRequest
        var badResp = await client.PutAsJsonAsync(
            $"/api/v1/slo/policies/{DatabaseSeeder.CoreApiId}",
            new UpsertSloPolicyRequest("Invalid Target SLO", 88.0, 250, 30, 6.0, 2.0, true),
            JsonOptions);
        badResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await badResp.Content.ReadFromJsonAsync<ValidationProblemDetails>(JsonOptions);
        problem.Should().NotBeNull();
        problem!.Errors.Should().ContainKey("TargetAvailabilityPct");

        // 3. Create a fresh endpoint, attach a 7-day 99.9% SLO policy, probe healthy, then update policy via PUT
        var epResp = await client.PostAsJsonAsync("/api/v1/endpoints", new CreateEndpointRequest(
            "HTTP-SLO-01",
            "SLO Compliance Target API",
            ProbeProtocol.Http,
            "http://localhost/api/v1/diagnostics/ping?service=slo-check&status=200&jitterMs=0",
            Port: null,
            ExpectedStatusCode: 200,
            TimeoutMs: 2000,
            IntervalSeconds: 15,
            DegradedThresholdMs: 250,
            ConsecutiveFailureThreshold: 2,
            EnvironmentTag: "Testing",
            RegionTag: "local"), JsonOptions);
        epResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var endpoint = await epResp.Content.ReadFromJsonAsync<MonitoredEndpointDto>(JsonOptions);

        var upsertResp = await client.PutAsJsonAsync(
            $"/api/v1/slo/policies/{endpoint!.Id}",
            new UpsertSloPolicyRequest("SLO Target 7d Objective", 99.9, 250, 7, 6.0, 2.0, true),
            JsonOptions);
        upsertResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var createdPolicy = await upsertResp.Content.ReadFromJsonAsync<SloComplianceStatusDto>(JsonOptions);
        createdPolicy!.ErrorBudgetMinutes.Should().Be(10.08);
        createdPolicy.ErrorBudgetRemainingPct.Should().Be(100.0);
        createdPolicy.ComplianceState.Should().Be("Compliant");

        // Probe healthy once and verify SLO compliance status updates sample count
        (await client.PostAsync($"/api/v1/endpoints/{endpoint.Id}/probe", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Update existing policy via PUT (idempotent upsert) to 30d window
        var updateResp = await client.PutAsJsonAsync(
            $"/api/v1/slo/policies/{endpoint.Id}",
            new UpsertSloPolicyRequest("SLO Target 30d Objective", 99.9, 300, 30, 5.0, 1.5, true),
            JsonOptions);
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedPolicy = await updateResp.Content.ReadFromJsonAsync<SloComplianceStatusDto>(JsonOptions);
        updatedPolicy!.PolicyName.Should().Be("SLO Target 30d Objective");
        updatedPolicy.WindowDays.Should().Be(30);
        updatedPolicy.ErrorBudgetMinutes.Should().Be(43.2);
        updatedPolicy.TotalSamples.Should().Be(1);
        updatedPolicy.FailedSamples.Should().Be(0);
        updatedPolicy.ComplianceState.Should().Be("Compliant");
    }

    [Fact]
    public async Task ActiveMaintenanceWindow_SuppressesIncidentOpeningAndAlertDispatch_DuringTcpOutage_WhilePersistingSamples()
    {
        var client = factory.CreateClient();

        // 1. Register a dedicated Slack simulator channel to prove zero alerts fire during maintenance
        var channelResp = await client.PostAsJsonAsync("/api/v1/alerts/channels", new CreateAlertChannelRequest(
            "Maintenance Silence Verification Slack",
            AlertChannelType.Slack,
            "http://localhost/api/v1/alerts/simulator/slack",
            "pt_maint_silence_hmac_secret_2026",
            IncidentSeverity.Warning,
            CooldownMinutes: 0,
            IsEnabled: true), JsonOptions);
        channelResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var channel = await channelResp.Content.ReadFromJsonAsync<AlertChannelDto>(JsonOptions);

        // 2. Start live loopback TcpListener and register TCP endpoint with ConsecutiveFailureThreshold = 2
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var epResp = await client.PostAsJsonAsync("/api/v1/endpoints", new CreateEndpointRequest(
            "TCP-MAINT-01",
            "Maintenance Silenced TCP Socket",
            ProbeProtocol.Tcp,
            "127.0.0.1",
            Port: port,
            ExpectedStatusCode: null,
            TimeoutMs: 1200,
            IntervalSeconds: 15,
            DegradedThresholdMs: 400,
            ConsecutiveFailureThreshold: 2,
            EnvironmentTag: "Testing",
            RegionTag: "local"), JsonOptions);
        epResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var endpoint = await epResp.Content.ReadFromJsonAsync<MonitoredEndpointDto>(JsonOptions);

        // Attach an SLO policy to track IsInMaintenance and burn rate across the outage
        var sloResp = await client.PutAsJsonAsync(
            $"/api/v1/slo/policies/{endpoint!.Id}",
            new UpsertSloPolicyRequest("TCP Maintenance Socket 7d SLO", 99.9, 150, 7, 6.0, 2.0, true),
            JsonOptions);
        sloResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Initial healthy probe while listener is running
        var healthyResp = await client.PostAsync($"/api/v1/endpoints/{endpoint.Id}/probe", null);
        healthyResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Open an active maintenance window covering this endpoint
        var now = DateTime.UtcNow;
        var maintResp = await client.PostAsJsonAsync("/api/v1/maintenance", new CreateMaintenanceWindowRequest(
            endpoint.Id,
            "Primary TCP Switchover",
            "Planned kernel & NIC firmware update",
            now.AddMinutes(-5),
            now.AddMinutes(30),
            "SRE Lead"), JsonOptions);
        maintResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var maintenanceWindow = await maintResp.Content.ReadFromJsonAsync<MaintenanceWindowDto>(JsonOptions);
        maintenanceWindow!.IsCurrentlyActive.Should().BeTrue();
        maintenanceWindow.Status.Should().Be("Active");

        // Confirm SLO status flags endpoint as in maintenance
        var inMaintStatus = await client.GetFromJsonAsync<List<SloComplianceStatusDto>>(
            $"/api/v1/slo/status?endpointId={endpoint.Id}", JsonOptions);
        inMaintStatus!.Single().IsInMaintenance.Should().BeTrue();

        // 4. Stop TcpListener to force real TCP connection failures and trip ConsecutiveFailureThreshold (2x)
        listener.Stop();

        var fail1 = await client.PostAsync($"/api/v1/endpoints/{endpoint.Id}/probe", null);
        fail1.StatusCode.Should().Be(HttpStatusCode.OK);
        var fail2 = await client.PostAsync($"/api/v1/endpoints/{endpoint.Id}/probe", null);
        fail2.StatusCode.Should().Be(HttpStatusCode.OK);
        var downEvent = await fail2.Content.ReadFromJsonAsync<LiveProbeEventDto>(JsonOptions);
        downEvent!.IsSuccess.Should().BeFalse();
        downEvent.HealthState.Should().Be("Down");

        // 5. Prove telemetry samples STILL persisted to the database
        var samples = await client.GetFromJsonAsync<List<LiveProbeEventDto>>(
            $"/api/v1/telemetry/samples/recent?endpointId={endpoint.Id}&limit=10", JsonOptions);
        samples.Should().NotBeNull();
        samples!.Count.Should().Be(3);
        samples.Count(s => !s.IsSuccess).Should().Be(2);

        // 6. Prove incident creation AND alert dispatch were completely suppressed!
        var incidents = await client.GetFromJsonAsync<List<IncidentDto>>(
            $"/api/v1/incidents?endpointId={endpoint.Id}", JsonOptions);
        incidents.Should().BeEmpty();

        var dispatches = await client.GetFromJsonAsync<List<AlertDispatchLogDto>>(
            $"/api/v1/alerts/dispatches?channelId={channel!.Id}", JsonOptions);
        dispatches.Should().BeEmpty();

        // 7. Cancel the maintenance window and verify status updates
        var cancelResp = await client.PostAsync($"/api/v1/maintenance/{maintenanceWindow.Id}/cancel", null);
        cancelResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelled = await cancelResp.Content.ReadFromJsonAsync<MaintenanceWindowDto>(JsonOptions);
        cancelled!.IsCancelled.Should().BeTrue();
        cancelled.IsCurrentlyActive.Should().BeFalse();
        cancelled.Status.Should().Be("Cancelled");

        var postCancelStatus = await client.GetFromJsonAsync<List<SloComplianceStatusDto>>(
            $"/api/v1/slo/status?endpointId={endpoint.Id}", JsonOptions);
        var sloAfterOutage = postCancelStatus!.Single();
        sloAfterOutage.IsInMaintenance.Should().BeFalse();
        sloAfterOutage.TotalSamples.Should().Be(3);
        sloAfterOutage.FailedSamples.Should().Be(2);
        sloAfterOutage.ComplianceState.Should().Be("Breached");
        sloAfterOutage.ErrorBudgetRemainingPct.Should().Be(0.0);

        // Clean up the test alert channel so it does not affect sibling tests
        await client.DeleteAsync($"/api/v1/alerts/channels/{channel.Id}");
    }

    [Fact]
    public async Task SloStatus_ComputesMultiWindowBurnRate_Across5m1hAnd30m6hWindows()
    {
        var client = factory.CreateClient();

        var epResp = await client.PostAsJsonAsync("/api/v1/endpoints", new CreateEndpointRequest(
            "HTTP-MWBR-01",
            "Multi-Window Burn-Rate Target API",
            ProbeProtocol.Http,
            "http://localhost/api/v1/diagnostics/ping?service=mwbr&status=200&jitterMs=0",
            Port: null,
            ExpectedStatusCode: 200,
            TimeoutMs: 2000,
            IntervalSeconds: 15,
            DegradedThresholdMs: 250,
            ConsecutiveFailureThreshold: 3,
            EnvironmentTag: "Testing",
            RegionTag: "local"), JsonOptions);
        epResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var endpoint = await epResp.Content.ReadFromJsonAsync<MonitoredEndpointDto>(JsonOptions);

        var sloResp = await client.PutAsJsonAsync(
            $"/api/v1/slo/policies/{endpoint!.Id}",
            new UpsertSloPolicyRequest("MWBR 30d Tier-0 SLO", 99.9, 250, 30, FastBurnThreshold: 6.0, SlowBurnThreshold: 2.0, IsEnabled: true),
            JsonOptions);
        sloResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Ingest 10 samples in the last 2 minutes with 2 failures (20% error => 200x burn in 5m and 1h)
        var now = DateTime.UtcNow;
        var batchItems = Enumerable.Range(0, 10)
            .Select(i => new BatchIngestItemDto(
                endpoint.Id,
                now.AddSeconds(-10 * (i + 1)),
                ProbeProtocol.Http,
                IsSuccess: i >= 2,
                StatusCode: i >= 2 ? 200 : 503,
                DnsLookupMs: 2.0,
                TcpConnectMs: 5.0,
                TtfbMs: 20.0,
                TotalLatencyMs: 30.0,
                ResponseBytes: 256,
                i >= 2 ? ProbeErrorCategory.None : ProbeErrorCategory.HttpStatusMismatch,
                i >= 2 ? null : "HTTP 503",
                "mwbr-test-worker"))
            .ToList();

        var ingestResp = await client.PostAsJsonAsync("/api/v1/telemetry/batch", new BatchIngestRequest(batchItems), JsonOptions);
        ingestResp.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var statuses = await client.GetFromJsonAsync<List<SloComplianceStatusDto>>(
            $"/api/v1/slo/status?endpointId={endpoint.Id}", JsonOptions);
        var status = statuses!.Single();

        status.MultiWindowBurnRate.Should().NotBeNull();
        status.MultiWindowBurnRate!.FastBurnAlertActive.Should().BeTrue();
        status.MultiWindowBurnRate.AlertLevel.Should().Be("FastBurn");
        status.MultiWindowBurnRate.ShortFastBurnRate.Should().BeGreaterThanOrEqualTo(6.0);
        status.MultiWindowBurnRate.LongFastBurnRate.Should().BeGreaterThanOrEqualTo(6.0);
    }
}
