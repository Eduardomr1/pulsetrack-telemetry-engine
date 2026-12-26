namespace PulseTrack.Application.DTOs;

public sealed record UpsertSloPolicyRequest(
    string Name,
    double TargetAvailabilityPct,
    int TargetP95LatencyMs,
    int WindowDays = 30,
    double FastBurnThreshold = 6.0,
    double SlowBurnThreshold = 2.0,
    bool IsEnabled = true);

public sealed record MultiWindowBurnRateDto(
    double ShortFastBurnRate,
    double LongFastBurnRate,
    double ShortSlowBurnRate,
    double LongSlowBurnRate,
    bool FastBurnAlertActive,
    bool SlowBurnAlertActive,
    string AlertLevel);

public sealed record SloComplianceStatusDto(
    Guid PolicyId,
    Guid EndpointId,
    string EndpointCode,
    string EndpointName,
    string PolicyName,
    double TargetAvailabilityPct,
    int TargetP95LatencyMs,
    int WindowDays,
    double FastBurnThreshold,
    double SlowBurnThreshold,
    bool IsEnabled,
    int TotalSamples,
    int FailedSamples,
    double ObservedAvailabilityPct,
    double ObservedP95LatencyMs,
    double ErrorBudgetMinutes,
    double ErrorBudgetConsumedMinutes,
    double ErrorBudgetRemainingPct,
    double BurnRate,
    bool LatencySloMet,
    bool AvailabilitySloMet,
    string ComplianceState,
    bool IsInMaintenance,
    DateTime EvaluatedAtUtc,
    MultiWindowBurnRateDto? MultiWindowBurnRate = null);

public sealed record CreateMaintenanceWindowRequest(
    Guid? EndpointId,
    string Title,
    string Reason,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    string CreatedBy);

public sealed record MaintenanceWindowDto(
    Guid Id,
    Guid? EndpointId,
    string? EndpointCode,
    string? EndpointName,
    bool IsGlobal,
    string Title,
    string Reason,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    string CreatedBy,
    bool IsCancelled,
    bool IsCurrentlyActive,
    string Status,
    DateTime CreatedAtUtc);
