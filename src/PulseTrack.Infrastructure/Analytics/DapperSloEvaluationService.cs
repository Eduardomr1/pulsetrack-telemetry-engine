using System.Data;
using System.Globalization;
using Dapper;
using Microsoft.EntityFrameworkCore;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Entities;
using PulseTrack.Domain.Exceptions;
using PulseTrack.Infrastructure.Persistence;

namespace PulseTrack.Infrastructure.Analytics;

public sealed class DapperSloEvaluationService(
    PulseTrackDbContext dbContext,
    ISloRepository sloRepository,
    IMonitoredEndpointRepository endpointRepository,
    IUnitOfWork unitOfWork) : ISloEvaluationService
{
    private static readonly TimeSpan FastShortWindow = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FastLongWindow = TimeSpan.FromMinutes(60);
    private static readonly TimeSpan SlowShortWindow = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan SlowLongWindow = TimeSpan.FromHours(6);

    public async Task<IReadOnlyList<SloComplianceStatusDto>> GetComplianceStatusAsync(
        Guid? endpointId = null,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var connection = await OpenConnectionAsync(cancellationToken);
        var isSqlServer = dbContext.Database.IsSqlServer();

        var sloTable = isSqlServer ? "telemetry.SloPolicies" : "SloPolicies";
        var epTable = isSqlServer ? "telemetry.MonitoredEndpoints" : "MonitoredEndpoints";
        var sampleTable = isSqlServer ? "telemetry.ProbeSamples" : "ProbeSamples";
        var maintTable = isSqlServer ? "telemetry.MaintenanceWindows" : "MaintenanceWindows";
        var epParam = isSqlServer ? (object?)endpointId : endpointId?.ToString().ToUpperInvariant();

        var policySql = isSqlServer
            ? $"""
               SELECT
                   p.Id, p.EndpointId, e.Code AS EndpointCode, e.Name AS EndpointName,
                   p.Name, p.TargetAvailabilityPct, p.TargetP95LatencyMs, p.WindowDays,
                   p.FastBurnThreshold, p.SlowBurnThreshold, p.IsEnabled, p.CreatedAtUtc
               FROM {sloTable} p
               INNER JOIN {epTable} e ON e.Id = p.EndpointId
               WHERE (@EndpointId IS NULL OR p.EndpointId = @EndpointId)
               ORDER BY e.Code;
               """
            : $"""
               SELECT
                   p.Id, p.EndpointId, e.Code AS EndpointCode, e.Name AS EndpointName,
                   p.Name, p.TargetAvailabilityPct, p.TargetP95LatencyMs, p.WindowDays,
                   p.FastBurnThreshold, p.SlowBurnThreshold, p.IsEnabled, p.CreatedAtUtc
               FROM {sloTable} p
               INNER JOIN {epTable} e ON UPPER(e.Id) = UPPER(p.EndpointId)
               WHERE (@EndpointId IS NULL OR UPPER(p.EndpointId) = @EndpointId)
               ORDER BY e.Code;
               """;

        var policyRows = (await connection.QueryAsync<SloPolicyRow>(
            new CommandDefinition(policySql, new { EndpointId = epParam }, cancellationToken: cancellationToken))).ToList();

        if (policyRows.Count == 0)
        {
            return [];
        }

        var maxWindowDays = policyRows.Max(p => p.WindowDays);
        var earliestCutoff = now.AddDays(-maxWindowDays);

        var sampleFilter = isSqlServer
            ? "(@EndpointId IS NULL OR EndpointId = @EndpointId)"
            : "(@EndpointId IS NULL OR UPPER(EndpointId) = @EndpointId)";

        var sampleRows = (await connection.QueryAsync<SloSampleRow>(
            new CommandDefinition(
                $"SELECT EndpointId, RecordedAtUtc, IsSuccess, TotalLatencyMs FROM {sampleTable} WHERE RecordedAtUtc >= @Cutoff AND {sampleFilter};",
                new { Cutoff = earliestCutoff, EndpointId = epParam },
                cancellationToken: cancellationToken))).ToList();

        var activeWindows = (await connection.QueryAsync<MaintenanceWindowRow>(
            new CommandDefinition(
                $"SELECT EndpointId, StartsAtUtc, EndsAtUtc, IsCancelled FROM {maintTable} WHERE IsCancelled = 0;",
                cancellationToken: cancellationToken)))
            .Where(w => !w.IsCancelled && now >= w.ParsedStartsAt && now < w.ParsedEndsAt)
            .ToList();

        var hasGlobalMaintenance = activeWindows.Any(w => !w.ParsedEndpointId.HasValue);
        var endpointsInMaintenance = activeWindows
            .Where(w => w.ParsedEndpointId.HasValue)
            .Select(w => w.ParsedEndpointId!.Value)
            .ToHashSet();

        var samplesByEndpoint = sampleRows
            .GroupBy(s => s.ParsedEndpointId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var fastShortCutoff = now - FastShortWindow;
        var fastLongCutoff = now - FastLongWindow;
        var slowShortCutoff = now - SlowShortWindow;
        var slowLongCutoff = now - SlowLongWindow;

        return policyRows.Select(row =>
        {
            var policy = new SloPolicy(
                row.ParsedEndpointId,
                row.Name,
                row.TargetAvailabilityPct,
                row.TargetP95LatencyMs,
                row.WindowDays,
                row.FastBurnThreshold,
                row.SlowBurnThreshold,
                row.IsEnabled,
                row.ParsedId,
                row.ParsedCreatedAt);

            samplesByEndpoint.TryGetValue(row.ParsedEndpointId, out var allEndpointSamples);
            var windowCutoff = now.AddDays(-policy.WindowDays);
            var windowSamples = allEndpointSamples is null
                ? []
                : allEndpointSamples.Where(s => s.ParsedRecordedAt >= windowCutoff).ToList();

            var totalSamples = windowSamples.Count;
            var failedSamples = windowSamples.Count(s => !s.IsSuccess);
            var sortedLatencies = windowSamples.Select(s => s.TotalLatencyMs).OrderBy(x => x).ToList();
            var observedP95 = TelemetryStatisticsCalculator.Percentile(sortedLatencies, 0.95);

            var fastShortCounts = CountWindow(windowSamples, fastShortCutoff);
            var fastLongCounts = CountWindow(windowSamples, fastLongCutoff);
            var slowShortCounts = CountWindow(windowSamples, slowShortCutoff);
            var slowLongCounts = CountWindow(windowSamples, slowLongCutoff);

            var evaluation = policy.Evaluate(
                totalSamples,
                failedSamples,
                observedP95,
                fastLongCounts.TotalSamples > 0 ? fastLongCounts.TotalSamples : null,
                fastLongCounts.TotalSamples > 0 ? fastLongCounts.FailedSamples : null);

            var multiWindow = policy.EvaluateMultiWindowBurnRate(
                fastShortCounts,
                fastLongCounts,
                slowShortCounts,
                slowLongCounts);

            var isInMaintenance = hasGlobalMaintenance || endpointsInMaintenance.Contains(row.ParsedEndpointId);

            return new SloComplianceStatusDto(
                policy.Id,
                policy.EndpointId,
                row.EndpointCode,
                row.EndpointName,
                policy.Name,
                policy.TargetAvailabilityPct,
                policy.TargetP95LatencyMs,
                policy.WindowDays,
                policy.FastBurnThreshold,
                policy.SlowBurnThreshold,
                policy.IsEnabled,
                totalSamples,
                failedSamples,
                evaluation.ObservedAvailabilityPct,
                observedP95,
                evaluation.ErrorBudgetMinutes,
                evaluation.ErrorBudgetConsumedMinutes,
                evaluation.ErrorBudgetRemainingPct,
                evaluation.BurnRate,
                evaluation.LatencySloMet,
                evaluation.AvailabilitySloMet,
                evaluation.ComplianceState.ToString(),
                isInMaintenance,
                now,
                new MultiWindowBurnRateDto(
                    multiWindow.ShortFastBurnRate,
                    multiWindow.LongFastBurnRate,
                    multiWindow.ShortSlowBurnRate,
                    multiWindow.LongSlowBurnRate,
                    multiWindow.FastBurnAlertActive,
                    multiWindow.SlowBurnAlertActive,
                    multiWindow.AlertLevel.ToString()));
        }).ToList();
    }

    public async Task<SloComplianceStatusDto> UpsertPolicyAsync(
        Guid endpointId,
        UpsertSloPolicyRequest request,
        CancellationToken cancellationToken = default)
    {
        var endpoint = await endpointRepository.GetByIdAsync(endpointId, cancellationToken)
            ?? throw new NotFoundException(nameof(MonitoredEndpoint), endpointId);

        var existing = await sloRepository.GetByEndpointIdAsync(endpoint.Id, cancellationToken);
        if (existing is null)
        {
            var policy = new SloPolicy(
                endpoint.Id,
                request.Name,
                request.TargetAvailabilityPct,
                request.TargetP95LatencyMs,
                request.WindowDays,
                request.FastBurnThreshold,
                request.SlowBurnThreshold,
                request.IsEnabled);

            await sloRepository.AddAsync(policy, cancellationToken);
        }
        else
        {
            existing.Update(
                request.Name,
                request.TargetAvailabilityPct,
                request.TargetP95LatencyMs,
                request.WindowDays,
                request.FastBurnThreshold,
                request.SlowBurnThreshold,
                request.IsEnabled);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        var statuses = await GetComplianceStatusAsync(endpoint.Id, cancellationToken);
        return statuses.Single();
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

    private static BurnRateWindowCounts CountWindow(List<SloSampleRow> samples, DateTime cutoffUtc)
    {
        var total = 0;
        var failed = 0;
        foreach (var sample in samples)
        {
            if (sample.ParsedRecordedAt >= cutoffUtc)
            {
                total++;
                if (!sample.IsSuccess)
                {
                    failed++;
                }
            }
        }

        return new BurnRateWindowCounts(total, failed);
    }

    private static DateTime ParseUtc(object value) =>
        value is DateTime dt
            ? DateTime.SpecifyKind(dt, DateTimeKind.Utc)
            : DateTime.Parse(value.ToString()!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

    private sealed class SloPolicyRow
    {
        public object Id { get; init; } = default!;
        public object EndpointId { get; init; } = default!;
        public string EndpointCode { get; init; } = string.Empty;
        public string EndpointName { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public double TargetAvailabilityPct { get; init; }
        public int TargetP95LatencyMs { get; init; }
        public int WindowDays { get; init; }
        public double FastBurnThreshold { get; init; }
        public double SlowBurnThreshold { get; init; }
        public bool IsEnabled { get; init; }
        public object CreatedAtUtc { get; init; } = default!;

        public Guid ParsedId => Id is Guid g ? g : Guid.Parse(Id.ToString()!);
        public Guid ParsedEndpointId => EndpointId is Guid g ? g : Guid.Parse(EndpointId.ToString()!);
        public DateTime ParsedCreatedAt => ParseUtc(CreatedAtUtc);
    }

    private sealed class SloSampleRow
    {
        public object EndpointId { get; init; } = default!;
        public object RecordedAtUtc { get; init; } = default!;
        public bool IsSuccess { get; init; }
        public double TotalLatencyMs { get; init; }

        public Guid ParsedEndpointId => EndpointId is Guid g ? g : Guid.Parse(EndpointId.ToString()!);
        public DateTime ParsedRecordedAt => ParseUtc(RecordedAtUtc);
    }

    private sealed class MaintenanceWindowRow
    {
        public object? EndpointId { get; init; }
        public object StartsAtUtc { get; init; } = default!;
        public object EndsAtUtc { get; init; } = default!;
        public bool IsCancelled { get; init; }

        public Guid? ParsedEndpointId => EndpointId switch
        {
            null or DBNull => null,
            Guid g => g,
            _ => Guid.Parse(EndpointId.ToString()!)
        };

        public DateTime ParsedStartsAt => ParseUtc(StartsAtUtc);
        public DateTime ParsedEndsAt => ParseUtc(EndsAtUtc);
    }
}
