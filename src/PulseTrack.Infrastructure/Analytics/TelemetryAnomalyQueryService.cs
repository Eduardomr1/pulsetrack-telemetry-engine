using System.Data;
using System.Globalization;
using Dapper;
using Microsoft.EntityFrameworkCore;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;
using PulseTrack.Infrastructure.Persistence;

namespace PulseTrack.Infrastructure.Analytics;

public sealed class TelemetryAnomalyQueryService(
    PulseTrackDbContext dbContext,
    ILatencyAnomalyDetector anomalyDetector) : ITelemetryAnomalyQueryService
{
    public async Task<AnomalySummaryDto> GetAnomaliesAsync(
        int windowHours = 24,
        double zThreshold = 2.0,
        CancellationToken cancellationToken = default)
    {
        var clampedWindowHours = Math.Clamp(windowHours, 1, 168);
        var clampedThreshold = double.IsFinite(zThreshold)
            ? Math.Clamp(zThreshold, 0.5, 10.0)
            : 2.0;

        var connection = await OpenConnectionAsync(cancellationToken);
        var isSqlServer = dbContext.Database.IsSqlServer();
        var epTable = isSqlServer ? "telemetry.MonitoredEndpoints" : "MonitoredEndpoints";
        var sampleTable = isSqlServer ? "telemetry.ProbeSamples" : "ProbeSamples";
        var cutoff = DateTime.UtcNow.AddHours(-clampedWindowHours);

        var endpoints = (await connection.QueryAsync<EndpointRow>(
            new CommandDefinition(
                $"SELECT Id, Name FROM {epTable} ORDER BY Code;",
                cancellationToken: cancellationToken))).ToList();

        var samples = (await connection.QueryAsync<LatencySampleRow>(
            new CommandDefinition(
                $"SELECT EndpointId, TotalLatencyMs, RecordedAtUtc FROM {sampleTable} WHERE RecordedAtUtc >= @Cutoff ORDER BY RecordedAtUtc ASC, Id ASC;",
                new { Cutoff = cutoff },
                cancellationToken: cancellationToken))).ToList();

        var grouped = samples
            .GroupBy(s => s.ParsedEndpointId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var seriesList = new List<EndpointLatencySeries>(endpoints.Count);
        foreach (var ep in endpoints)
        {
            if (!grouped.TryGetValue(ep.ParsedId, out var list) || list.Count == 0)
            {
                continue;
            }

            var latencies = list.Select(s => s.TotalLatencyMs).ToList();
            var latestRecordedAt = list[^1].ParsedRecordedAt;
            seriesList.Add(new EndpointLatencySeries(ep.ParsedId, ep.Name, latencies, latestRecordedAt));
        }

        return anomalyDetector.DetectAnomalies(seriesList, clampedThreshold);
    }

    private async Task<IDbConnection> OpenConnectionAsync(CancellationToken ct)
    {
        var conn = dbContext.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(ct);
        }

        return conn;
    }

    private sealed class EndpointRow
    {
        public object Id { get; init; } = default!;
        public string Name { get; init; } = string.Empty;
        public Guid ParsedId => Id is Guid g ? g : Guid.Parse(Id.ToString()!);
    }

    private sealed class LatencySampleRow
    {
        public object EndpointId { get; init; } = default!;
        public double TotalLatencyMs { get; init; }
        public object RecordedAtUtc { get; init; } = default!;

        public Guid ParsedEndpointId => EndpointId is Guid g ? g : Guid.Parse(EndpointId.ToString()!);
        public DateTime ParsedRecordedAt => RecordedAtUtc is DateTime dt
            ? DateTime.SpecifyKind(dt, DateTimeKind.Utc)
            : DateTime.Parse(RecordedAtUtc.ToString()!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
    }
}
