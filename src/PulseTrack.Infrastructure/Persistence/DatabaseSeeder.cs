using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PulseTrack.Application.Abstractions;
using PulseTrack.Domain.Entities;
using PulseTrack.Domain.Enums;

namespace PulseTrack.Infrastructure.Persistence;

public sealed class DatabaseSeeder(
    PulseTrackDbContext dbContext,
    IProbeSampleStore sampleStore,
    ILogger<DatabaseSeeder> logger)
{
    public static readonly Guid CoreApiId = Guid.Parse("A1000000-0000-0000-0000-000000000001");
    public static readonly Guid PaymentsApiId = Guid.Parse("A1000000-0000-0000-0000-000000000002");
    public static readonly Guid SqlTcpId = Guid.Parse("A1000000-0000-0000-0000-000000000003");
    public static readonly Guid AuthApiId = Guid.Parse("A1000000-0000-0000-0000-000000000004");
    public static readonly Guid GatewayTcpId = Guid.Parse("A1000000-0000-0000-0000-000000000005");
    public static readonly Guid SlackSimulatorChannelId = Guid.Parse("C3000000-0000-0000-0000-000000000001");
    public static readonly Guid WebhookSimulatorChannelId = Guid.Parse("C3000000-0000-0000-0000-000000000002");
    public static readonly Guid SloCoreApiId = Guid.Parse("E4000000-0000-0000-0000-000000000001");
    public static readonly Guid SloPaymentsApiId = Guid.Parse("E4000000-0000-0000-0000-000000000002");
    public static readonly Guid SloSqlTcpId = Guid.Parse("E4000000-0000-0000-0000-000000000003");
    public static readonly Guid SloAuthApiId = Guid.Parse("E4000000-0000-0000-0000-000000000004");
    public static readonly Guid SloGatewayTcpId = Guid.Parse("E4000000-0000-0000-0000-000000000005");

    public async Task SeedAsync(string? selfPingBaseUrl = null, CancellationToken cancellationToken = default)
    {
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        var baseUrl = string.IsNullOrWhiteSpace(selfPingBaseUrl) ? "http://localhost:5150" : selfPingBaseUrl.TrimEnd('/');
        var now = DateTime.UtcNow;

        if (!await dbContext.MonitoredEndpoints.AnyAsync(cancellationToken))
        {
            var epCore = new MonitoredEndpoint("API-CORE-01", "Core Gateway Health API", ProbeProtocol.Http, $"{baseUrl}/api/v1/diagnostics/ping?service=core-gateway", null, 200, 3000, 15, 250, 3, "Production", "us-west-2", CoreApiId);
            var epPay = new MonitoredEndpoint("API-PAY-02", "Payments Settlement Engine", ProbeProtocol.Http, $"{baseUrl}/api/v1/diagnostics/ping?service=payments&jitterMs=80", null, 200, 4000, 15, 320, 3, "Production", "us-east-1", PaymentsApiId);
            var epAuth = new MonitoredEndpoint("API-AUTH-03", "Identity OAuth2 Token Edge", ProbeProtocol.Http, $"{baseUrl}/api/v1/diagnostics/ping?service=identity-edge", null, 200, 3000, 20, 200, 2, "Production", "eu-west-1", AuthApiId);
            var epSql = new MonitoredEndpoint("TCP-SQL-01", "Primary SQL Server Socket", ProbeProtocol.Tcp, "127.0.0.1", 1433, null, 2500, 20, 120, 2, "Production", "us-west-2", SqlTcpId);
            var epGw = new MonitoredEndpoint("TCP-GW-02", "Internal Ingress TCP Socket", ProbeProtocol.Tcp, "127.0.0.1", 5150, null, 2500, 20, 100, 3, "Staging", "us-west-2", GatewayTcpId);

            epCore.RecordProbeOutcome(true, 34.2, now.AddSeconds(-12));
            epPay.RecordProbeOutcome(true, 118.6, now.AddSeconds(-10));
            epAuth.RecordProbeOutcome(true, 42.1, now.AddSeconds(-8));
            epSql.RecordProbeOutcome(true, 4.8, now.AddSeconds(-9));
            epGw.RecordProbeOutcome(true, 2.1, now.AddSeconds(-6));

            await dbContext.MonitoredEndpoints.AddRangeAsync([epCore, epPay, epAuth, epSql, epGw], cancellationToken);

            var resolvedIncident = new TelemetryIncident(
                PaymentsApiId,
                IncidentSeverity.Warning,
                "Transient 503 Latency Spike on Payments Settlement Engine",
                "Short upstream saturation burst exceeded 320 ms SLA threshold; automatically recovered on subsequent healthy probes.",
                2,
                482.5,
                now.AddMinutes(-42));
            resolvedIncident.Acknowledge("On-Call SRE", now.AddMinutes(-39));
            resolvedIncident.Resolve("Latency returned to nominal baseline (118 ms).", now.AddMinutes(-34));

            await dbContext.Incidents.AddAsync(resolvedIncident, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);

            var historicalBatch = new List<ProbeSample>(45);
            for (var i = 0; i < 15; i++)
            {
                var ts = now.AddMinutes(-(i * 3 + 1));
                historicalBatch.Add(new ProbeSample(CoreApiId, ts, ProbeProtocol.Http, true, 200, 1.1, 4.4, 21.5 + (i % 6) * 3.0, 28.0 + (i % 6) * 4.1, 248, ProbeErrorCategory.None, null, "seed-worker-01"));
                var isBurstFail = i == 6;
                historicalBatch.Add(new ProbeSample(
                    PaymentsApiId,
                    ts,
                    ProbeProtocol.Http,
                    !isBurstFail,
                    isBurstFail ? 503 : 200,
                    2.0,
                    8.2,
                    86.0 + (i % 5) * 16.0,
                    104.0 + (i % 5) * 23.0,
                    312,
                    isBurstFail ? ProbeErrorCategory.HttpStatusMismatch : ProbeErrorCategory.None,
                    isBurstFail ? "Transient 503 upstream burst" : null,
                    "seed-worker-01"));
                historicalBatch.Add(new ProbeSample(SqlTcpId, ts, ProbeProtocol.Tcp, true, null, 0.3, 3.1 + (i % 4) * 0.8, 0, 3.4 + (i % 4) * 0.8, 0, ProbeErrorCategory.None, null, "seed-worker-02"));
            }

            await sampleStore.BulkInsertAsync(historicalBatch, cancellationToken);
            logger.LogInformation("Seeded PulseTrack endpoints, historical time-series batch ({Count} samples), and incident log.", historicalBatch.Count);
        }

        if (!await dbContext.AlertChannels.AnyAsync(cancellationToken))
        {
            var slackSimulator = new AlertChannel(
                "SRE Slack Simulator (#incidents)",
                AlertChannelType.Slack,
                $"{baseUrl}/api/v1/alerts/simulator/slack",
                "pt_sim_slack_secret_2026",
                IncidentSeverity.Warning,
                cooldownMinutes: 5,
                isEnabled: true,
                id: SlackSimulatorChannelId,
                createdAtUtc: now);

            var webhookSimulator = new AlertChannel(
                "Pager / Ops Webhook Simulator",
                AlertChannelType.GenericWebhook,
                $"{baseUrl}/api/v1/alerts/simulator/webhook",
                "pt_sim_webhook_secret_2026",
                IncidentSeverity.Critical,
                cooldownMinutes: 5,
                isEnabled: true,
                id: WebhookSimulatorChannelId,
                createdAtUtc: now);

            await dbContext.AlertChannels.AddRangeAsync([slackSimulator, webhookSimulator], cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Seeded default PulseTrack Slack and GenericWebhook simulator alert channels.");
        }

        if (!await dbContext.SloPolicies.AnyAsync(cancellationToken))
        {
            var existingEndpointIds = await dbContext.MonitoredEndpoints
                .AsNoTracking()
                .Select(e => e.Id)
                .ToListAsync(cancellationToken);

            var endpointSet = existingEndpointIds.ToHashSet();
            var defaultPolicies = new List<SloPolicy>();

            if (endpointSet.Contains(CoreApiId))
            {
                defaultPolicies.Add(new SloPolicy(CoreApiId, "Core Gateway 30d Tier-1 SLO", 99.9, 250, 30, 6.0, 2.0, true, SloCoreApiId, now));
            }

            if (endpointSet.Contains(PaymentsApiId))
            {
                defaultPolicies.Add(new SloPolicy(PaymentsApiId, "Payments Settlement 30d Tier-0 SLO", 99.95, 320, 30, 6.0, 2.0, true, SloPaymentsApiId, now));
            }

            if (endpointSet.Contains(SqlTcpId))
            {
                defaultPolicies.Add(new SloPolicy(SqlTcpId, "Primary SQL Socket 30d Tier-0 SLO", 99.99, 100, 30, 6.0, 2.0, true, SloSqlTcpId, now));
            }

            if (endpointSet.Contains(AuthApiId))
            {
                defaultPolicies.Add(new SloPolicy(AuthApiId, "Identity Edge 7d Fast-Feedback SLO", 99.9, 200, 7, 6.0, 2.0, true, SloAuthApiId, now));
            }

            if (endpointSet.Contains(GatewayTcpId))
            {
                defaultPolicies.Add(new SloPolicy(GatewayTcpId, "Staging Ingress 7d Baseline SLO", 99.5, 120, 7, 6.0, 2.0, true, SloGatewayTcpId, now));
            }

            if (defaultPolicies.Count > 0)
            {
                await dbContext.SloPolicies.AddRangeAsync(defaultPolicies, cancellationToken);
                await dbContext.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Seeded {Count} default PulseTrack SLO error-budget policies.", defaultPolicies.Count);
            }
        }
    }
}
