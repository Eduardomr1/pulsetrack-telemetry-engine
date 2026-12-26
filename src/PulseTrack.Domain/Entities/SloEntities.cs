using PulseTrack.Domain.Enums;
using PulseTrack.Domain.Exceptions;

namespace PulseTrack.Domain.Entities;

public sealed record SloEvaluationSnapshot(
    double ObservedAvailabilityPct,
    double ErrorBudgetMinutes,
    double ErrorBudgetConsumedMinutes,
    double ErrorBudgetRemainingPct,
    double BurnRate,
    bool AvailabilitySloMet,
    bool LatencySloMet,
    SloComplianceState ComplianceState);

public sealed record BurnRateWindowCounts(int TotalSamples, int FailedSamples);

public sealed record MultiWindowBurnRateSnapshot(
    double ShortFastBurnRate,
    double LongFastBurnRate,
    double ShortSlowBurnRate,
    double LongSlowBurnRate,
    bool FastBurnAlertActive,
    bool SlowBurnAlertActive,
    BurnRateAlertLevel AlertLevel);

public sealed class SloPolicy
{
    public const double MinAvailabilityPctExclusive = 90.0;
    public const double MaxAvailabilityPctInclusive = 99.999;
    public const int MinWindowDays = 1;
    public const int MaxWindowDays = 90;
    public const int MinLatencyMs = 10;
    public const int MaxLatencyMs = 60_000;

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EndpointId { get; private set; }
    public MonitoredEndpoint? Endpoint { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public double TargetAvailabilityPct { get; private set; } = 99.9;
    public int TargetP95LatencyMs { get; private set; } = 300;
    public int WindowDays { get; private set; } = 30;
    public double FastBurnThreshold { get; private set; } = 6.0;
    public double SlowBurnThreshold { get; private set; } = 2.0;
    public bool IsEnabled { get; private set; } = true;
    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;
    public DateTime? UpdatedAtUtc { get; private set; }

    private SloPolicy() { }

    public SloPolicy(
        Guid endpointId,
        string name,
        double targetAvailabilityPct = 99.9,
        int targetP95LatencyMs = 300,
        int windowDays = 30,
        double fastBurnThreshold = 6.0,
        double slowBurnThreshold = 2.0,
        bool isEnabled = true,
        Guid? id = null,
        DateTime? createdAtUtc = null)
    {
        if (endpointId == Guid.Empty)
        {
            throw new BusinessRuleValidationException("slo.invalid_endpoint_id", "A valid EndpointId is required for an SLO policy.");
        }

        ValidatePolicyParameters(name, targetAvailabilityPct, targetP95LatencyMs, windowDays, fastBurnThreshold, slowBurnThreshold);

        if (id.HasValue)
        {
            Id = id.Value;
        }

        EndpointId = endpointId;
        Name = name.Trim();
        TargetAvailabilityPct = Math.Round(targetAvailabilityPct, 3);
        TargetP95LatencyMs = targetP95LatencyMs;
        WindowDays = windowDays;
        FastBurnThreshold = Math.Round(fastBurnThreshold, 2);
        SlowBurnThreshold = Math.Round(slowBurnThreshold, 2);
        IsEnabled = isEnabled;
        CreatedAtUtc = NormalizeUtc(createdAtUtc ?? DateTime.UtcNow);
    }

    public double AllowedErrorFraction => (100.0 - TargetAvailabilityPct) / 100.0;

    public double ComputeErrorBudgetMinutes() =>
        Math.Round(WindowDays * 1440.0 * AllowedErrorFraction, 2);

    public void Update(
        string name,
        double targetAvailabilityPct,
        int targetP95LatencyMs,
        int windowDays,
        double fastBurnThreshold,
        double slowBurnThreshold,
        bool isEnabled,
        DateTime? utcNow = null)
    {
        ValidatePolicyParameters(name, targetAvailabilityPct, targetP95LatencyMs, windowDays, fastBurnThreshold, slowBurnThreshold);

        Name = name.Trim();
        TargetAvailabilityPct = Math.Round(targetAvailabilityPct, 3);
        TargetP95LatencyMs = targetP95LatencyMs;
        WindowDays = windowDays;
        FastBurnThreshold = Math.Round(fastBurnThreshold, 2);
        SlowBurnThreshold = Math.Round(slowBurnThreshold, 2);
        IsEnabled = isEnabled;
        UpdatedAtUtc = NormalizeUtc(utcNow ?? DateTime.UtcNow);
    }

    public SloEvaluationSnapshot Evaluate(
        int windowTotalSamples,
        int windowFailedSamples,
        double observedP95LatencyMs,
        int? recentTotalSamples = null,
        int? recentFailedSamples = null)
    {
        var total = Math.Max(0, windowTotalSamples);
        var failed = Math.Clamp(windowFailedSamples, 0, total);
        var windowMinutes = WindowDays * 1440.0;
        var allowedErrorFraction = AllowedErrorFraction;
        var errorBudgetMinutes = windowMinutes * allowedErrorFraction;

        if (total == 0)
        {
            return new SloEvaluationSnapshot(
                ObservedAvailabilityPct: 100.0,
                ErrorBudgetMinutes: Math.Round(errorBudgetMinutes, 2),
                ErrorBudgetConsumedMinutes: 0.0,
                ErrorBudgetRemainingPct: 100.0,
                BurnRate: 0.0,
                AvailabilitySloMet: true,
                LatencySloMet: true,
                ComplianceState: SloComplianceState.Compliant);
        }

        var windowErrorFraction = (double)failed / total;
        var observedAvailabilityPct = (1.0 - windowErrorFraction) * 100.0;
        var consumedMinutes = windowMinutes * windowErrorFraction;
        var remainingPct = errorBudgetMinutes <= 0
            ? 0.0
            : Math.Clamp((1.0 - (consumedMinutes / errorBudgetMinutes)) * 100.0, 0.0, 100.0);

        var windowBurnRate = allowedErrorFraction <= 0 ? 0.0 : windowErrorFraction / allowedErrorFraction;
        var effectiveBurnRate = windowBurnRate;

        if (recentTotalSamples.HasValue && recentTotalSamples.Value > 0)
        {
            var recentTotal = recentTotalSamples.Value;
            var recentFailed = Math.Clamp(recentFailedSamples ?? 0, 0, recentTotal);
            var recentErrorFraction = (double)recentFailed / recentTotal;
            var recentBurnRate = allowedErrorFraction <= 0 ? 0.0 : recentErrorFraction / allowedErrorFraction;
            effectiveBurnRate = Math.Max(windowBurnRate, recentBurnRate);
        }

        var availabilitySloMet = windowErrorFraction <= allowedErrorFraction + 1e-12;
        var latencySloMet = observedP95LatencyMs <= TargetP95LatencyMs;

        SloComplianceState complianceState;
        if (!availabilitySloMet || remainingPct <= 0.0 || effectiveBurnRate >= FastBurnThreshold)
        {
            complianceState = SloComplianceState.Breached;
        }
        else if (effectiveBurnRate >= SlowBurnThreshold || !latencySloMet || remainingPct < 25.0)
        {
            complianceState = SloComplianceState.Burning;
        }
        else
        {
            complianceState = SloComplianceState.Compliant;
        }

        return new SloEvaluationSnapshot(
            ObservedAvailabilityPct: Math.Round(observedAvailabilityPct, 3),
            ErrorBudgetMinutes: Math.Round(errorBudgetMinutes, 2),
            ErrorBudgetConsumedMinutes: Math.Round(consumedMinutes, 2),
            ErrorBudgetRemainingPct: Math.Round(remainingPct, 2),
            BurnRate: Math.Round(effectiveBurnRate, 2),
            AvailabilitySloMet: availabilitySloMet,
            LatencySloMet: latencySloMet,
            ComplianceState: complianceState);
    }

    public MultiWindowBurnRateSnapshot EvaluateMultiWindowBurnRate(
        BurnRateWindowCounts fiveMinuteWindow,
        BurnRateWindowCounts oneHourWindow,
        BurnRateWindowCounts thirtyMinuteWindow,
        BurnRateWindowCounts sixHourWindow)
    {
        var shortFast = ComputeWindowBurnRate(fiveMinuteWindow);
        var longFast = ComputeWindowBurnRate(oneHourWindow);
        var shortSlow = ComputeWindowBurnRate(thirtyMinuteWindow);
        var longSlow = ComputeWindowBurnRate(sixHourWindow);

        var fastAlertActive = shortFast >= FastBurnThreshold && longFast >= FastBurnThreshold;
        var slowAlertActive = shortSlow >= SlowBurnThreshold && longSlow >= SlowBurnThreshold;

        var level = fastAlertActive
            ? BurnRateAlertLevel.FastBurn
            : slowAlertActive
                ? BurnRateAlertLevel.SlowBurn
                : BurnRateAlertLevel.None;

        return new MultiWindowBurnRateSnapshot(
            ShortFastBurnRate: Math.Round(shortFast, 2),
            LongFastBurnRate: Math.Round(longFast, 2),
            ShortSlowBurnRate: Math.Round(shortSlow, 2),
            LongSlowBurnRate: Math.Round(longSlow, 2),
            FastBurnAlertActive: fastAlertActive,
            SlowBurnAlertActive: slowAlertActive,
            AlertLevel: level);
    }

    private double ComputeWindowBurnRate(BurnRateWindowCounts window)
    {
        var total = Math.Max(0, window.TotalSamples);
        if (total == 0 || AllowedErrorFraction <= 0)
        {
            return 0.0;
        }

        var failed = Math.Clamp(window.FailedSamples, 0, total);
        var errorFraction = (double)failed / total;
        return errorFraction / AllowedErrorFraction;
    }

    private static void ValidatePolicyParameters(
        string name,
        double targetAvailabilityPct,
        int targetP95LatencyMs,
        int windowDays,
        double fastBurnThreshold,
        double slowBurnThreshold)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new BusinessRuleValidationException("slo.invalid_name", "SLO policy name is required.");
        }

        if (double.IsNaN(targetAvailabilityPct)
            || double.IsInfinity(targetAvailabilityPct)
            || targetAvailabilityPct <= MinAvailabilityPctExclusive
            || targetAvailabilityPct > MaxAvailabilityPctInclusive)
        {
            throw new BusinessRuleValidationException(
                "slo.invalid_availability_target",
                "TargetAvailabilityPct must be within (90.0, 99.999].");
        }

        if (targetP95LatencyMs < MinLatencyMs || targetP95LatencyMs > MaxLatencyMs)
        {
            throw new BusinessRuleValidationException(
                "slo.invalid_latency_target",
                $"TargetP95LatencyMs must be between {MinLatencyMs} and {MaxLatencyMs} ms.");
        }

        if (windowDays < MinWindowDays || windowDays > MaxWindowDays)
        {
            throw new BusinessRuleValidationException(
                "slo.invalid_window_days",
                $"WindowDays must be between {MinWindowDays} and {MaxWindowDays} days.");
        }

        if (double.IsNaN(slowBurnThreshold)
            || double.IsInfinity(slowBurnThreshold)
            || double.IsNaN(fastBurnThreshold)
            || double.IsInfinity(fastBurnThreshold)
            || slowBurnThreshold <= 0
            || fastBurnThreshold <= slowBurnThreshold)
        {
            throw new BusinessRuleValidationException(
                "slo.invalid_burn_thresholds",
                "FastBurnThreshold must be strictly greater than SlowBurnThreshold, and SlowBurnThreshold must be positive.");
        }
    }

    private static DateTime NormalizeUtc(DateTime value) =>
        value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}

public sealed class MaintenanceWindow
{
    public static readonly TimeSpan MaxDuration = TimeSpan.FromDays(30);

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid? EndpointId { get; private set; }
    public MonitoredEndpoint? Endpoint { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Reason { get; private set; } = string.Empty;
    public DateTime StartsAtUtc { get; private set; }
    public DateTime EndsAtUtc { get; private set; }
    public string CreatedBy { get; private set; } = string.Empty;
    public bool IsCancelled { get; private set; }
    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;

    private MaintenanceWindow() { }

    public MaintenanceWindow(
        Guid? endpointId,
        string title,
        string reason,
        DateTime startsAtUtc,
        DateTime endsAtUtc,
        string createdBy,
        Guid? id = null,
        DateTime? createdAtUtc = null)
    {
        if (endpointId.HasValue && endpointId.Value == Guid.Empty)
        {
            throw new BusinessRuleValidationException("maintenance.invalid_endpoint_id", "EndpointId cannot be an empty GUID.");
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            throw new BusinessRuleValidationException("maintenance.invalid_title", "Maintenance window title is required.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new BusinessRuleValidationException("maintenance.invalid_reason", "Maintenance window reason is required.");
        }

        if (string.IsNullOrWhiteSpace(createdBy))
        {
            throw new BusinessRuleValidationException("maintenance.invalid_creator", "Maintenance window creator is required.");
        }

        var normalizedStart = NormalizeUtc(startsAtUtc);
        var normalizedEnd = NormalizeUtc(endsAtUtc);

        if (normalizedEnd <= normalizedStart)
        {
            throw new BusinessRuleValidationException(
                "maintenance.invalid_time_range",
                "Maintenance window EndsAtUtc must be strictly after StartsAtUtc.");
        }

        if (normalizedEnd - normalizedStart > MaxDuration)
        {
            throw new BusinessRuleValidationException(
                "maintenance.duration_exceeded",
                "Maintenance window duration cannot exceed 30 days.");
        }

        if (id.HasValue)
        {
            Id = id.Value;
        }

        EndpointId = endpointId;
        Title = title.Trim();
        Reason = reason.Trim();
        StartsAtUtc = normalizedStart;
        EndsAtUtc = normalizedEnd;
        CreatedBy = createdBy.Trim();
        IsCancelled = false;
        CreatedAtUtc = NormalizeUtc(createdAtUtc ?? DateTime.UtcNow);
    }

    public bool IsGlobal => !EndpointId.HasValue;

    public bool IsActiveAt(DateTime utcNow)
    {
        if (IsCancelled)
        {
            return false;
        }

        var normalizedNow = NormalizeUtc(utcNow);
        return normalizedNow >= StartsAtUtc && normalizedNow < EndsAtUtc;
    }

    public bool AppliesTo(Guid endpointId) =>
        !EndpointId.HasValue || EndpointId.Value == endpointId;

    public bool IsActiveForEndpointAt(Guid endpointId, DateTime utcNow) =>
        AppliesTo(endpointId) && IsActiveAt(utcNow);

    public string GetStatusAt(DateTime utcNow)
    {
        if (IsCancelled)
        {
            return "Cancelled";
        }

        var normalizedNow = NormalizeUtc(utcNow);
        if (normalizedNow < StartsAtUtc)
        {
            return "Scheduled";
        }

        return normalizedNow < EndsAtUtc ? "Active" : "Completed";
    }

    public void Cancel()
    {
        if (IsCancelled)
        {
            return;
        }

        IsCancelled = true;
    }

    private static DateTime NormalizeUtc(DateTime value) =>
        value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
