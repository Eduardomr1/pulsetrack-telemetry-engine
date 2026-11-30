using FluentAssertions;
using PulseTrack.Application.DTOs;
using PulseTrack.Application.Validators;
using PulseTrack.Domain.Entities;
using PulseTrack.Domain.Enums;
using PulseTrack.Domain.Exceptions;
using Xunit;

namespace PulseTrack.UnitTests;

public sealed class SloAndMaintenanceTests
{
    private static readonly Guid SampleEndpointId = Guid.Parse("A1000000-0000-0000-0000-000000000001");

    [Theory]
    [InlineData(90.0)]
    [InlineData(85.5)]
    [InlineData(100.0)]
    [InlineData(101.0)]
    public void SloPolicy_InvalidTargetAvailability_ThrowsBusinessRuleValidationException(double invalidAvailability)
    {
        var act = () => new SloPolicy(SampleEndpointId, "Invalid Avail SLO", targetAvailabilityPct: invalidAvailability);

        act.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "slo.invalid_availability_target");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-7)]
    [InlineData(91)]
    public void SloPolicy_InvalidWindowDays_ThrowsBusinessRuleValidationException(int invalidDays)
    {
        var act = () => new SloPolicy(SampleEndpointId, "Invalid Window SLO", windowDays: invalidDays);

        act.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "slo.invalid_window_days");
    }

    [Fact]
    public void SloPolicy_InvalidBurnThresholdsOrIdentity_ThrowsBusinessRuleValidationException()
    {
        var badBurn = () => new SloPolicy(SampleEndpointId, "Bad Burn", fastBurnThreshold: 2.0, slowBurnThreshold: 2.0);
        badBurn.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "slo.invalid_burn_thresholds");

        var zeroSlow = () => new SloPolicy(SampleEndpointId, "Zero Slow", fastBurnThreshold: 6.0, slowBurnThreshold: 0.0);
        zeroSlow.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "slo.invalid_burn_thresholds");

        var emptyEndpoint = () => new SloPolicy(Guid.Empty, "Empty Endpoint");
        emptyEndpoint.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "slo.invalid_endpoint_id");

        var blankName = () => new SloPolicy(SampleEndpointId, "   ");
        blankName.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "slo.invalid_name");
    }

    [Fact]
    public void SloPolicy_ErrorBudgetAndBurnRateMath_ComputesCompliantBurningAndBreachedStates()
    {
        var policy30d = new SloPolicy(
            SampleEndpointId,
            "Core API 30d Tier-1 SLO",
            targetAvailabilityPct: 99.9,
            targetP95LatencyMs: 250,
            windowDays: 30,
            fastBurnThreshold: 6.0,
            slowBurnThreshold: 2.0);

        var policy7d = new SloPolicy(
            SampleEndpointId,
            "Edge API 7d SLO",
            targetAvailabilityPct: 99.9,
            targetP95LatencyMs: 200,
            windowDays: 7);

        // Exact error budgets: 30d * 1440m * 0.001 = 43.20m | 7d * 1440m * 0.001 = 10.08m
        policy30d.ComputeErrorBudgetMinutes().Should().Be(43.2);
        policy7d.ComputeErrorBudgetMinutes().Should().Be(10.08);

        // 1. No samples yet -> 100% remaining, 0.0x burn, Compliant
        var emptyEval = policy30d.Evaluate(0, 0, 0);
        emptyEval.ErrorBudgetMinutes.Should().Be(43.2);
        emptyEval.ErrorBudgetRemainingPct.Should().Be(100.0);
        emptyEval.BurnRate.Should().Be(0.0);
        emptyEval.ComplianceState.Should().Be(SloComplianceState.Compliant);

        // 2. Half budget consumed (1 failure in 2000 = 0.05% error vs 0.1% allowed => 0.5x burn, 50% remaining) -> Compliant
        var compliantEval = policy30d.Evaluate(windowTotalSamples: 2000, windowFailedSamples: 1, observedP95LatencyMs: 140.0);
        compliantEval.ObservedAvailabilityPct.Should().Be(99.95);
        compliantEval.ErrorBudgetConsumedMinutes.Should().Be(21.6);
        compliantEval.ErrorBudgetRemainingPct.Should().Be(50.0);
        compliantEval.BurnRate.Should().Be(0.5);
        compliantEval.AvailabilitySloMet.Should().BeTrue();
        compliantEval.LatencySloMet.Should().BeTrue();
        compliantEval.ComplianceState.Should().Be(SloComplianceState.Compliant);

        // 3. Budget still 50% remaining, but recent 1h window has 1/250 failures (0.4% => 4.0x slow burn) -> Burning
        var slowBurnEval = policy30d.Evaluate(
            windowTotalSamples: 2000,
            windowFailedSamples: 1,
            observedP95LatencyMs: 140.0,
            recentTotalSamples: 250,
            recentFailedSamples: 1);
        slowBurnEval.ErrorBudgetRemainingPct.Should().Be(50.0);
        slowBurnEval.BurnRate.Should().Be(4.0);
        slowBurnEval.AvailabilitySloMet.Should().BeTrue();
        slowBurnEval.ComplianceState.Should().Be(SloComplianceState.Burning);

        // 4. 100% availability, but P95 latency exceeds 250ms target -> Burning
        var latencyMissEval = policy30d.Evaluate(windowTotalSamples: 500, windowFailedSamples: 0, observedP95LatencyMs: 315.4);
        latencyMissEval.AvailabilitySloMet.Should().BeTrue();
        latencyMissEval.LatencySloMet.Should().BeFalse();
        latencyMissEval.ComplianceState.Should().Be(SloComplianceState.Burning);

        // 5. Recent spike triggers Fast Burn (>= 6.0x) -> Breached
        var fastBurnEval = policy30d.Evaluate(
            windowTotalSamples: 2000,
            windowFailedSamples: 1,
            observedP95LatencyMs: 120.0,
            recentTotalSamples: 100,
            recentFailedSamples: 1);
        fastBurnEval.BurnRate.Should().Be(10.0);
        fastBurnEval.ComplianceState.Should().Be(SloComplianceState.Breached);

        // 6. Full window availability below 99.9% (2/1000 = 0.2% error) -> budget exhausted, Breached
        var exhaustedEval = policy30d.Evaluate(windowTotalSamples: 1000, windowFailedSamples: 2, observedP95LatencyMs: 95.0);
        exhaustedEval.ObservedAvailabilityPct.Should().Be(99.8);
        exhaustedEval.ErrorBudgetConsumedMinutes.Should().Be(86.4);
        exhaustedEval.ErrorBudgetRemainingPct.Should().Be(0.0);
        exhaustedEval.BurnRate.Should().Be(2.0);
        exhaustedEval.AvailabilitySloMet.Should().BeFalse();
        exhaustedEval.ComplianceState.Should().Be(SloComplianceState.Breached);
    }

    [Fact]
    public void MaintenanceWindow_IsActiveAt_AppliesTo_AndCancel_WorkDeterministically()
    {
        var starts = new DateTime(2026, 11, 30, 14, 0, 0, DateTimeKind.Utc);
        var ends = starts.AddHours(2);
        var otherEndpointId = Guid.Parse("A1000000-0000-0000-0000-000000000002");

        var scoped = new MaintenanceWindow(
            SampleEndpointId,
            "SQL Failover Drill",
            "Planned primary replica switchover",
            starts,
            ends,
            "On-Call SRE");

        scoped.IsGlobal.Should().BeFalse();
        scoped.AppliesTo(SampleEndpointId).Should().BeTrue();
        scoped.AppliesTo(otherEndpointId).Should().BeFalse();

        // Half-open [StartsAtUtc, EndsAtUtc) boundary checks
        scoped.IsActiveAt(starts.AddSeconds(-1)).Should().BeFalse();
        scoped.GetStatusAt(starts.AddSeconds(-1)).Should().Be("Scheduled");
        scoped.IsActiveAt(starts).Should().BeTrue();
        scoped.GetStatusAt(starts).Should().Be("Active");
        scoped.IsActiveAt(starts.AddMinutes(45)).Should().BeTrue();
        scoped.IsActiveAt(ends).Should().BeFalse();
        scoped.GetStatusAt(ends).Should().Be("Completed");

        // Cancel immediately deactivates window and is idempotent
        scoped.Cancel();
        scoped.IsCancelled.Should().BeTrue();
        scoped.IsActiveAt(starts.AddMinutes(45)).Should().BeFalse();
        scoped.GetStatusAt(starts.AddMinutes(45)).Should().Be("Cancelled");
        scoped.Cancel();
        scoped.IsCancelled.Should().BeTrue();

        // Global maintenance applies to every endpoint
        var globalWindow = new MaintenanceWindow(
            null,
            "Global Cluster Upgrade",
            "Kubernetes control-plane patch",
            starts,
            ends,
            "Platform Team");
        globalWindow.IsGlobal.Should().BeTrue();
        globalWindow.IsActiveForEndpointAt(SampleEndpointId, starts.AddMinutes(10)).Should().BeTrue();
        globalWindow.IsActiveForEndpointAt(otherEndpointId, starts.AddMinutes(10)).Should().BeTrue();
    }

    [Fact]
    public void MaintenanceWindow_InvalidTimeRangeOrExcessiveDuration_ThrowsBusinessRuleValidationException()
    {
        var starts = new DateTime(2026, 11, 30, 14, 0, 0, DateTimeKind.Utc);

        var reversed = () => new MaintenanceWindow(null, "Bad Range", "Testing", starts, starts.AddMinutes(-5), "SRE");
        reversed.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "maintenance.invalid_time_range");

        var equal = () => new MaintenanceWindow(null, "Zero Length", "Testing", starts, starts, "SRE");
        equal.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "maintenance.invalid_time_range");

        var tooLong = () => new MaintenanceWindow(null, "Month Plus", "Testing", starts, starts.AddDays(31), "SRE");
        tooLong.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "maintenance.duration_exceeded");
    }

    [Fact]
    public void SloAndMaintenanceValidators_ValidateRequestsCleanly()
    {
        var sloValidator = new UpsertSloPolicyRequestValidator();
        var badSlo = new UpsertSloPolicyRequest("No", 90.0, 5, WindowDays: 120, FastBurnThreshold: 1.5, SlowBurnThreshold: 2.0);
        var badSloRes = sloValidator.Validate(badSlo);
        badSloRes.IsValid.Should().BeFalse();
        badSloRes.Errors.Should().HaveCountGreaterThanOrEqualTo(5);

        var goodSlo = new UpsertSloPolicyRequest("Payments Tier-0 SLO", 99.95, 320, WindowDays: 30, FastBurnThreshold: 6.0, SlowBurnThreshold: 2.0);
        sloValidator.Validate(goodSlo).IsValid.Should().BeTrue();

        var maintValidator = new CreateMaintenanceWindowRequestValidator();
        var now = new DateTime(2026, 11, 30, 15, 0, 0, DateTimeKind.Utc);
        var badMaint = new CreateMaintenanceWindowRequest(Guid.Empty, "X", "Y", now, now.AddMinutes(-10), "A");
        var badMaintRes = maintValidator.Validate(badMaint);
        badMaintRes.IsValid.Should().BeFalse();
        badMaintRes.Errors.Should().HaveCountGreaterThanOrEqualTo(5);

        var goodMaint = new CreateMaintenanceWindowRequest(null, "Blue/Green Cutover", "Release v2.4 deployment", now, now.AddHours(1), "Release Bot");
        maintValidator.Validate(goodMaint).IsValid.Should().BeTrue();
    }
}
