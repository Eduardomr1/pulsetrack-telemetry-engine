using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Entities;
using PulseTrack.Domain.Enums;
using PulseTrack.Infrastructure.Alerting;
using PulseTrack.IntegrationTests.TestInfrastructure;
using Xunit;

namespace PulseTrack.IntegrationTests;

public sealed class AlertNotificationIntegrationTests(PulseTrackWebAppFactory factory)
    : IClassFixture<PulseTrackWebAppFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task TrippingEndpointOutage_DispatchesVerifiedHmacAlertToSimulator_AndRecordsDispatchLog()
    {
        var client = factory.CreateClient();
        const string signingSecret = "pt_int_slack_hmac_secret_2026";

        // 1. Register a dedicated Slack simulator channel for Critical incidents
        var channelReq = new CreateAlertChannelRequest(
            "Integration Critical Slack",
            AlertChannelType.Slack,
            "http://localhost/api/v1/alerts/simulator/slack",
            signingSecret,
            IncidentSeverity.Critical,
            CooldownMinutes: 5,
            IsEnabled: true);

        var channelResp = await client.PostAsJsonAsync("/api/v1/alerts/channels", channelReq, JsonOptions);
        channelResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var channel = await channelResp.Content.ReadFromJsonAsync<AlertChannelDto>(JsonOptions);
        channel.Should().NotBeNull();

        // 2. Start a live loopback TcpListener and register an endpoint with ConsecutiveFailureThreshold=2
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var epResp = await client.PostAsJsonAsync("/api/v1/endpoints", new CreateEndpointRequest(
            "TCP-ALRT-01",
            "Alert Outage Integration Socket",
            ProbeProtocol.Tcp,
            "127.0.0.1",
            Port: port,
            ExpectedStatusCode: null,
            TimeoutMs: 1200,
            IntervalSeconds: 15,
            DegradedThresholdMs: 500,
            ConsecutiveFailureThreshold: 2,
            EnvironmentTag: "Testing",
            RegionTag: "local"), JsonOptions);
        epResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var endpoint = await epResp.Content.ReadFromJsonAsync<MonitoredEndpointDto>(JsonOptions);

        // 3. Probe healthy once, then stop listener and probe twice to trip an outage & open a Critical incident
        (await client.PostAsync($"/api/v1/endpoints/{endpoint!.Id}/probe", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        listener.Stop();

        await client.PostAsync($"/api/v1/endpoints/{endpoint.Id}/probe", null);
        var downProbeResp = await client.PostAsync($"/api/v1/endpoints/{endpoint.Id}/probe", null);
        downProbeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var downProbe = await downProbeResp.Content.ReadFromJsonAsync<LiveProbeEventDto>(JsonOptions);
        downProbe!.HealthState.Should().Be("Down");

        // 4. Verify the incident opened and an HMAC-verified Slack alert was automatically dispatched & logged
        var incidents = await client.GetFromJsonAsync<List<IncidentDto>>($"/api/v1/incidents?endpointId={endpoint.Id}&status=Open", JsonOptions);
        incidents.Should().NotBeNullOrEmpty();
        var openedIncident = incidents!.First();

        var dispatches = await client.GetFromJsonAsync<List<AlertDispatchLogDto>>($"/api/v1/alerts/dispatches?channelId={channel!.Id}", JsonOptions);
        dispatches.Should().NotBeNullOrEmpty();

        var incidentLog = dispatches!.First(d => d.IncidentId == openedIncident.Id);
        incidentLog.EventType.Should().Be(AlertEventTypes.IncidentOpened);
        incidentLog.Succeeded.Should().BeTrue();
        incidentLog.HttpStatusCode.Should().Be((int)HttpStatusCode.Accepted);
        incidentLog.DurationMs.Should().BeGreaterThanOrEqualTo(0);

        AlertPayloadBuilder.VerifySignature(incidentLog.PayloadJson, signingSecret, incidentLog.SignatureHeader)
            .Should().BeTrue();

        using var payloadDoc = JsonDocument.Parse(incidentLog.PayloadJson);
        payloadDoc.RootElement.GetProperty("blocks").GetArrayLength().Should().BeGreaterThanOrEqualTo(3);

        // Verify channel LastNotifiedAtUtc updated
        var allChannels = await client.GetFromJsonAsync<List<AlertChannelDto>>("/api/v1/alerts/channels", JsonOptions);
        allChannels!.Single(c => c.Id == channel.Id).LastNotifiedAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task AlertChannelManagement_TestDispatch_AutoResolve_And_SimulatorSignatureRejection_WorkEndToEnd()
    {
        var client = factory.CreateClient();
        const string discordSecret = "pt_int_discord_hmac_secret_2026";

        // 1. Create Discord simulator channel
        var createResp = await client.PostAsJsonAsync("/api/v1/alerts/channels", new CreateAlertChannelRequest(
            "Discord SRE War-Room",
            AlertChannelType.Discord,
            "http://localhost/api/v1/alerts/simulator/discord",
            discordSecret,
            IncidentSeverity.Warning,
            CooldownMinutes: 10,
            IsEnabled: true), JsonOptions);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var channel = await createResp.Content.ReadFromJsonAsync<AlertChannelDto>(JsonOptions);

        // 2. Send Test Alert via POST /api/v1/alerts/channels/{id}/test
        var testResp = await client.PostAsync($"/api/v1/alerts/channels/{channel!.Id}/test", null);
        testResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var testLog = await testResp.Content.ReadFromJsonAsync<AlertDispatchLogDto>(JsonOptions);
        testLog!.EventType.Should().Be(AlertEventTypes.AlertTest);
        testLog.Succeeded.Should().BeTrue();
        testLog.HttpStatusCode.Should().Be((int)HttpStatusCode.Accepted);
        AlertPayloadBuilder.VerifySignature(testLog.PayloadJson, discordSecret, testLog.SignatureHeader).Should().BeTrue();

        // 3. Trip an HTTP outage and auto-recover to verify both incident.opened & incident.resolved dispatches
        var epResp = await client.PostAsJsonAsync("/api/v1/endpoints", new CreateEndpointRequest(
            "HTTP-ALRT-02",
            "Diagnostics Auto-Recovery API",
            ProbeProtocol.Http,
            "http://localhost/api/v1/diagnostics/ping?service=recovery&status=503&jitterMs=0",
            Port: null,
            ExpectedStatusCode: 200,
            TimeoutMs: 2000,
            IntervalSeconds: 15,
            DegradedThresholdMs: 500,
            ConsecutiveFailureThreshold: 1,
            EnvironmentTag: "Testing",
            RegionTag: "local"), JsonOptions);
        epResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var ep = await epResp.Content.ReadFromJsonAsync<MonitoredEndpointDto>(JsonOptions);

        await client.PostAsync($"/api/v1/endpoints/{ep!.Id}/probe", null);

        // Switch target back to HTTP 200 and probe healthy -> auto-resolves active incident & dispatches incident.resolved
        var updateResp = await client.PutAsJsonAsync($"/api/v1/endpoints/{ep.Id}", new UpdateEndpointRequest(
            ep.Name,
            "http://localhost/api/v1/diagnostics/ping?service=recovery&status=200&jitterMs=0",
            null,
            200,
            ep.TimeoutMs,
            ep.IntervalSeconds,
            ep.DegradedThresholdMs,
            ep.ConsecutiveFailureThreshold,
            ep.EnvironmentTag,
            ep.RegionTag,
            true), JsonOptions);
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);

        await client.PostAsync($"/api/v1/endpoints/{ep.Id}/probe", null);

        var channelLogs = await client.GetFromJsonAsync<List<AlertDispatchLogDto>>($"/api/v1/alerts/dispatches?channelId={channel.Id}", JsonOptions);
        channelLogs!.Select(l => l.EventType).Should().Contain([AlertEventTypes.AlertTest, AlertEventTypes.IncidentOpened, AlertEventTypes.IncidentResolved]);
        channelLogs.Should().OnlyContain(l => l.Succeeded && l.HttpStatusCode == 202);

        // 4. Simulator rejects tampered/invalid HMAC-SHA256 signature with 401 Unauthorized
        using var badReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/alerts/simulator/discord")
        {
            Content = new StringContent("{\"content\":\"tampered\"}", Encoding.UTF8, "application/json")
        };
        badReq.Headers.Add(AlertPayloadBuilder.SignatureHeaderName, "sha256=0000000000000000000000000000000000000000000000000000000000000000");
        badReq.Headers.Add(AlertPayloadBuilder.ChannelIdHeaderName, channel.Id.ToString("D"));

        var badSigResp = await client.SendAsync(badReq);
        badSigResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var problem = await badSigResp.Content.ReadFromJsonAsync<ProblemDetails>(JsonOptions);
        problem!.Extensions["errorCode"]!.ToString().Should().Be("alert.invalid_signature");

        // 5. Toggle pause/resume and delete channel
        var pauseResp = await client.PatchAsync($"/api/v1/alerts/channels/{channel.Id}/toggle", null);
        pauseResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var paused = await pauseResp.Content.ReadFromJsonAsync<AlertChannelDto>(JsonOptions);
        paused!.IsEnabled.Should().BeFalse();

        var deleteResp = await client.DeleteAsync($"/api/v1/alerts/channels/{channel.Id}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }
}
