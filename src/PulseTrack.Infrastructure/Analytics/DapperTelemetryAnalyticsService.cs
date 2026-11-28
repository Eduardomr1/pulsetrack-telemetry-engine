using System.Data;
using System.Globalization;
using Dapper;
using Microsoft.EntityFrameworkCore;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;
using PulseTrack.Infrastructure.Persistence;

namespace PulseTrack.Infrastructure.Analytics;

public static class TelemetryStatisticsCalculator
{
    /// <summary>
    /// Computes linear-interpolated percentile (matching SQL Server PERCENTILE_CONT).
    /// </summary>
    public static double Percentile(IReadOnlyList<double> sortedValues, double percentile)
    {
        if (sortedValues.Count == 0)
        {
            return 0;
        }

        if (sortedValues.Count == 1)
        {
            return Math.Round(sortedValues[0], 2);
        }

        var rank = Math.Clamp(percentile, 0.0, 1.0) * (sortedValues.Count - 1);
        var lowerIndex = (int)Math.Floor(rank);
        var upperIndex = (int)Math.Ceiling(rank);
        var weight = rank - lowerIndex;

        var interpolated = sortedValues[lowerIndex] + (sortedValues[upperIndex] - sortedValues[lowerIndex]) * weight;
        return Math.Round(interpolated, 2);
    }

    /// <summary>
    /// Computes Apdex score (0.00 to 1.00) using T = DegradedThresholdMs.
    /// Satisfied: success &amp;&amp; latency &lt;= T | Tolerating: success &amp;&amp; latency &lt;= 4*T | Frustrated: failure or &gt; 4*T.
    /// </summary>
    public static double ComputeApdex(IEnumerable<(bool IsSuccess, double LatencyMs)> samples, double thresholdMs)
    {
        var list = samples.ToList();
        if (list.Count == 0)
        {
            return 1.0;
        }

        var satisfied = 0;
        var tolerating = 0;
        var limit4T = thresholdMs * 4.0;

        foreach (var (ok, lat) in list)
        {
            if (!ok)
            {
                continue;
            }

            if (lat <= thresholdMs)
            {
                satisfied++;
            }
            else if (lat <= limit4T)
            {
                tolerating++;
            }
        }

        return Math.Round((satisfied + tolerating * 0.5) / list.Count, 3);
    }
}

public sealed class DapperTelemetryAnalyticsService(
    PulseTrackDbContext dbContext,
    ITelemetryIngestionChannel ingestionChannel) : ITelemetryAnalyticsService
{
    public async Task<TelemetryOverviewDto> GetOverviewAsync(int windowMinutes = 60, CancellationToken cancellationToken = default)
    {
        windowMinutes = Math.Clamp(windowMinutes, 5, 10_080);
        var endpoints = await GetEndpointMetricsAsync(windowMinutes, null, cancellationToken);
        var series = await GetLatencyTimeSeriesAsync(null, windowMinutes, windowMinutes <= 60 ? 5 : 15, cancellationToken);

        var connection = await OpenConnectionAsync(cancellationToken);
        var isSqlServer = dbContext.Database.IsSqlServer();
        var incTable = isSqlServer ? "telemetry.Incidents" : "Incidents";
        var sampleTable = isSqlServer ? "telemetry.ProbeSamples" : "ProbeSamples";
        var cutoff = DateTime.UtcNow.AddMinutes(-windowMinutes);

        var activeIncidents = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition($"SELECT COUNT(*) FROM {incTable} WHERE Status IN ('Open', 'Acknowledged');", cancellationToken: cancellationToken));

        var rawSamples = (await connection.QueryAsync<GlobalSampleRow>(
            new CommandDefinition(
                $"SELECT IsSuccess, TotalLatencyMs FROM {sampleTable} WHERE RecordedAtUtc >= @Cutoff;",
                new { Cutoff = cutoff },
                cancellationToken: cancellationToken))).ToList();

        var sortedLatencies = rawSamples.Select(s => s.TotalLatencyMs).OrderBy(x => x).ToList();
        var totalSamples = rawSamples.Count;
        var globalAvailability = totalSamples == 0
            ? 100.0
            : Math.Round(rawSamples.Count(s => s.IsSuccess) * 100.0 / totalSamples, 2);

        return new TelemetryOverviewDto(
            windowMinutes,
            endpoints.Count,
            endpoints.Count(e => e.CurrentHealthState == "Healthy"),
            endpoints.Count(e => e.CurrentHealthState == "Degraded"),
            endpoints.Count(e => e.CurrentHealthState == "Down"),
            activeIncidents,
            globalAvailability,
            TelemetryStatisticsCalculator.Percentile(sortedLatencies, 0.50),
            TelemetryStatisticsCalculator.Percentile(sortedLatencies, 0.95),
            TelemetryStatisticsCalculator.Percentile(sortedLatencies, 0.99),
            totalSamples,
            ingestionChannel.GetStats(),
            endpoints,
            series);
    }

    public async Task<IReadOnlyList<EndpointPercentileMetricsDto>> GetEndpointMetricsAsync(
        int windowMinutes = 60,
        Guid? endpointId = null,
        CancellationToken cancellationToken = default)
    {
        windowMinutes = Math.Clamp(windowMinutes, 5, 10_080);
        var connection = await OpenConnectionAsync(cancellationToken);
        var isSqlServer = dbContext.Database.IsSqlServer();
        var epTable = isSqlServer ? "telemetry.MonitoredEndpoints" : "MonitoredEndpoints";
        var sampleTable = isSqlServer ? "telemetry.ProbeSamples" : "ProbeSamples";
        var cutoff = DateTime.UtcNow.AddMinutes(-windowMinutes);
        var epParam = isSqlServer ? (object?)endpointId : endpointId?.ToString().ToUpperInvariant();

        var epFilter = isSqlServer
            ? "(@EndpointId IS NULL OR Id = @EndpointId)"
            : "(@EndpointId IS NULL OR UPPER(Id) = @EndpointId)";

        var endpoints = (await connection.QueryAsync<EndpointMetaRow>(
            new CommandDefinition(
                $"SELECT Id, Code, Name, Protocol, EnvironmentTag, CurrentHealthState, DegradedThresholdMs FROM {epTable} WHERE {epFilter} ORDER BY Code;",
                new { EndpointId = epParam },
                cancellationToken: cancellationToken))).ToList();

        var sampleFilter = isSqlServer
            ? "(@EndpointId IS NULL OR EndpointId = @EndpointId)"
            : "(@EndpointId IS NULL OR UPPER(EndpointId) = @EndpointId)";

        var samples = (await connection.QueryAsync<EndpointSampleRow>(
            new CommandDefinition(
                $"SELECT EndpointId, IsSuccess, TotalLatencyMs, TcpConnectMs FROM {sampleTable} WHERE RecordedAtUtc >= @Cutoff AND {sampleFilter};",
                new { Cutoff = cutoff, EndpointId = epParam },
                cancellationToken: cancellationToken))).ToList();

        var grouped = samples.GroupBy(s => s.ParsedEndpointId).ToDictionary(g => g.Key, g => g.ToList());

        return endpoints.Select(ep =>
        {
            grouped.TryGetValue(ep.ParsedId, out var list);
            list ??= [];

            var total = list.Count;
            var okCount = list.Count(s => s.IsSuccess);
            var avail = total == 0 ? 100.0 : Math.Round(okCount * 100.0 / total, 2);
            var sortedLat = list.Select(s => s.TotalLatencyMs).OrderBy(v => v).ToList();
            var avgLat = total == 0 ? 0.0 : Math.Round(list.Average(s => s.TotalLatencyMs), 2);
            var avgTcp = total == 0 ? 0.0 : Math.Round(list.Average(s => s.TcpConnectMs), 2);
            var maxLat = total == 0 ? 0.0 : Math.Round(sortedLat[^1], 2);
            var apdex = TelemetryStatisticsCalculator.ComputeApdex(list.Select(s => (s.IsSuccess, s.TotalLatencyMs)), ep.DegradedThresholdMs);

            return new EndpointPercentileMetricsDto(
                ep.ParsedId,
                ep.Code,
                ep.Name,
                ep.Protocol,
                ep.EnvironmentTag,
                ep.CurrentHealthState,
                total,
                okCount,
                avail,
                avgLat,
                avgTcp,
                TelemetryStatisticsCalculator.Percentile(sortedLat, 0.50),
                TelemetryStatisticsCalculator.Percentile(sortedLat, 0.95),
                TelemetryStatisticsCalculator.Percentile(sortedLat, 0.99),
                maxLat,
                apdex);
        }).ToList();
    }

    public async Task<IReadOnlyList<TimeSeriesPointDto>> GetLatencyTimeSeriesAsync(
        Guid? endpointId = null,
        int windowMinutes = 60,
        int bucketMinutes = 5,
        CancellationToken cancellationToken = default)
    {
        windowMinutes = Math.Clamp(windowMinutes, 5, 10_080);
        bucketMinutes = Math.Clamp(bucketMinutes, 1, 60);

        var connection = await OpenConnectionAsync(cancellationToken);
        var isSqlServer = dbContext.Database.IsSqlServer();
        var sampleTable = isSqlServer ? "telemetry.ProbeSamples" : "ProbeSamples";
        var cutoff = DateTime.UtcNow.AddMinutes(-windowMinutes);
        var epParam = isSqlServer ? (object?)endpointId : endpointId?.ToString().ToUpperInvariant();
        var sampleFilter = isSqlServer
            ? "(@EndpointId IS NULL OR EndpointId = @EndpointId)"
            : "(@EndpointId IS NULL OR UPPER(EndpointId) = @EndpointId)";

        var rows = (await connection.QueryAsync<SeriesRow>(
            new CommandDefinition(
                $"SELECT RecordedAtUtc, IsSuccess, TotalLatencyMs, TcpConnectMs FROM {sampleTable} WHERE RecordedAtUtc >= @Cutoff AND {sampleFilter} ORDER BY RecordedAtUtc ASC;",
                new { Cutoff = cutoff, EndpointId = epParam },
                cancellationToken: cancellationToken))).ToList();

        var bucketTicks = TimeSpan.FromMinutes(bucketMinutes).Ticks;

        return rows
            .GroupBy(r => new DateTime(r.ParsedRecordedAt.Ticks - (r.ParsedRecordedAt.Ticks % bucketTicks), DateTimeKind.Utc))
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var items = g.ToList();
                var sorted = items.Select(i => i.TotalLatencyMs).OrderBy(x => x).ToList();
                var okPct = Math.Round(items.Count(i => i.IsSuccess) * 100.0 / items.Count, 1);
                return new TimeSeriesPointDto(
                    g.Key,
                    g.Key.ToString("HH:mm", CultureInfo.InvariantCulture),
                    items.Count,
                    okPct,
                    Math.Round(items.Average(i => i.TotalLatencyMs), 2),
                    TelemetryStatisticsCalculator.Percentile(sorted, 0.95),
                    Math.Round(items.Average(i => i.TcpConnectMs), 2));
            })
            .ToList();
    }

    public async Task<IReadOnlyList<LiveProbeEventDto>> GetRecentSamplesAsync(
        Guid? endpointId = null,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        limit = Math.Clamp(limit, 1, 200);
        var connection = await OpenConnectionAsync(cancellationToken);
        var isSqlServer = dbContext.Database.IsSqlServer();
        var epTable = isSqlServer ? "telemetry.MonitoredEndpoints" : "MonitoredEndpoints";
        var sampleTable = isSqlServer ? "telemetry.ProbeSamples" : "ProbeSamples";
        var epParam = isSqlServer ? (object?)endpointId : endpointId?.ToString().ToUpperInvariant();

        var sql = isSqlServer
            ? $"""
               SELECT TOP (@Limit)
                   s.EndpointId, e.Code AS EndpointCode, e.Name AS EndpointName, s.Protocol,
                   s.RecordedAtUtc, s.IsSuccess, s.StatusCode, s.DnsLookupMs, s.TcpConnectMs,
                   s.TtfbMs, s.TotalLatencyMs, s.ResponseBytes, s.ErrorCategory, s.ErrorMessage,
                   e.CurrentHealthState AS HealthState, s.WorkerNode
               FROM {sampleTable} s
               INNER JOIN {epTable} e ON e.Id = s.EndpointId
               WHERE (@EndpointId IS NULL OR s.EndpointId = @EndpointId)
               ORDER BY s.RecordedAtUtc DESC, s.Id DESC;
               """
            : $"""
               SELECT
                   s.EndpointId, e.Code AS EndpointCode, e.Name AS EndpointName, s.Protocol,
                   s.RecordedAtUtc, s.IsSuccess, s.StatusCode, s.DnsLookupMs, s.TcpConnectMs,
                   s.TtfbMs, s.TotalLatencyMs, s.ResponseBytes, s.ErrorCategory, s.ErrorMessage,
                   e.CurrentHealthState AS HealthState, s.WorkerNode
               FROM {sampleTable} s
               INNER JOIN {epTable} e ON UPPER(e.Id) = UPPER(s.EndpointId)
               WHERE (@EndpointId IS NULL OR UPPER(s.EndpointId) = @EndpointId)
               ORDER BY s.RecordedAtUtc DESC, s.Id DESC
               LIMIT @Limit;
               """;

        var rows = await connection.QueryAsync<RecentSampleRow>(
            new CommandDefinition(sql, new { EndpointId = epParam, Limit = limit }, cancellationToken: cancellationToken));

        return rows.Select(r => new LiveProbeEventDto(
            r.ParsedEndpointId,
            r.EndpointCode,
            r.EndpointName,
            r.Protocol,
            r.ParsedRecordedAt,
            r.IsSuccess,
            r.StatusCode,
            r.DnsLookupMs,
            r.TcpConnectMs,
            r.TtfbMs,
            r.TotalLatencyMs,
            r.ResponseBytes,
            r.ErrorCategory,
            r.ErrorMessage,
            r.HealthState,
            r.WorkerNode)).ToList();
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

    private sealed class GlobalSampleRow
    {
        public bool IsSuccess { get; init; }
        public double TotalLatencyMs { get; init; }
    }

    private sealed class EndpointMetaRow
    {
        public object Id { get; init; } = default!;
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Protocol { get; init; } = string.Empty;
        public string EnvironmentTag { get; init; } = string.Empty;
        public string CurrentHealthState { get; init; } = string.Empty;
        public int DegradedThresholdMs { get; init; }
        public Guid ParsedId => Id is Guid g ? g : Guid.Parse(Id.ToString()!);
    }

    private sealed class EndpointSampleRow
    {
        public object EndpointId { get; init; } = default!;
        public bool IsSuccess { get; init; }
        public double TotalLatencyMs { get; init; }
        public double TcpConnectMs { get; init; }
        public Guid ParsedEndpointId => EndpointId is Guid g ? g : Guid.Parse(EndpointId.ToString()!);
    }

    private sealed class SeriesRow
    {
        public object RecordedAtUtc { get; init; } = default!;
        public bool IsSuccess { get; init; }
        public double TotalLatencyMs { get; init; }
        public double TcpConnectMs { get; init; }
        public DateTime ParsedRecordedAt => RecordedAtUtc is DateTime dt
            ? DateTime.SpecifyKind(dt, DateTimeKind.Utc)
            : DateTime.Parse(RecordedAtUtc.ToString()!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
    }

    private sealed class RecentSampleRow
    {
        public object EndpointId { get; init; } = default!;
        public string EndpointCode { get; init; } = string.Empty;
        public string EndpointName { get; init; } = string.Empty;
        public string Protocol { get; init; } = string.Empty;
        public object RecordedAtUtc { get; init; } = default!;
        public bool IsSuccess { get; init; }
        public int? StatusCode { get; init; }
        public double DnsLookupMs { get; init; }
        public double TcpConnectMs { get; init; }
        public double TtfbMs { get; init; }
        public double TotalLatencyMs { get; init; }
        public int ResponseBytes { get; init; }
        public string ErrorCategory { get; init; } = string.Empty;
        public string? ErrorMessage { get; init; }
        public string HealthState { get; init; } = string.Empty;
        public string WorkerNode { get; init; } = string.Empty;

        public Guid ParsedEndpointId => EndpointId is Guid g ? g : Guid.Parse(EndpointId.ToString()!);
        public DateTime ParsedRecordedAt => RecordedAtUtc is DateTime dt
            ? DateTime.SpecifyKind(dt, DateTimeKind.Utc)
            : DateTime.Parse(RecordedAtUtc.ToString()!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
    }
}
