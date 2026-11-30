import { describe, expect, it } from "vitest";
import type { MaintenanceWindowDto, SloComplianceStatusDto } from "../types/telemetry";
import {
  classifyBurnSeverity,
  computeBudgetBarTone,
  formatBurnRate,
  formatErrorBudgetMinutes,
  partitionMaintenanceWindows,
  summarizeSloCompliance
} from "./sloHelpers";

const sampleSlos: SloComplianceStatusDto[] = [
  {
    policyId: "p-1",
    endpointId: "ep-1",
    endpointCode: "API-CORE-01",
    endpointName: "Core Gateway",
    policyName: "Core 30d Tier-1",
    targetAvailabilityPct: 99.9,
    targetP95LatencyMs: 250,
    windowDays: 30,
    fastBurnThreshold: 6.0,
    slowBurnThreshold: 2.0,
    isEnabled: true,
    totalSamples: 1000,
    failedSamples: 0,
    observedAvailabilityPct: 100.0,
    observedP95LatencyMs: 42.5,
    errorBudgetMinutes: 43.2,
    errorBudgetConsumedMinutes: 0,
    errorBudgetRemainingPct: 100,
    burnRate: 0,
    latencySloMet: true,
    availabilitySloMet: true,
    complianceState: "Compliant",
    isInMaintenance: false,
    evaluatedAtUtc: "2026-11-30T15:00:00Z"
  },
  {
    policyId: "p-2",
    endpointId: "ep-2",
    endpointCode: "API-AUTH-03",
    endpointName: "Identity Edge",
    policyName: "Identity 7d Fast-Feedback",
    targetAvailabilityPct: 99.9,
    targetP95LatencyMs: 200,
    windowDays: 7,
    fastBurnThreshold: 6.0,
    slowBurnThreshold: 2.0,
    isEnabled: true,
    totalSamples: 2000,
    failedSamples: 1,
    observedAvailabilityPct: 99.95,
    observedP95LatencyMs: 245.0,
    errorBudgetMinutes: 10.08,
    errorBudgetConsumedMinutes: 5.04,
    errorBudgetRemainingPct: 50,
    burnRate: 3.2,
    latencySloMet: false,
    availabilitySloMet: true,
    complianceState: "Burning",
    isInMaintenance: true,
    evaluatedAtUtc: "2026-11-30T15:00:00Z"
  },
  {
    policyId: "p-3",
    endpointId: "ep-3",
    endpointCode: "API-PAY-02",
    endpointName: "Payments Settlement",
    policyName: "Payments 30d Tier-0",
    targetAvailabilityPct: 99.95,
    targetP95LatencyMs: 320,
    windowDays: 30,
    fastBurnThreshold: 6.0,
    slowBurnThreshold: 2.0,
    isEnabled: true,
    totalSamples: 500,
    failedSamples: 3,
    observedAvailabilityPct: 99.4,
    observedP95LatencyMs: 185.0,
    errorBudgetMinutes: 21.6,
    errorBudgetConsumedMinutes: 259.2,
    errorBudgetRemainingPct: 0,
    burnRate: 12.0,
    latencySloMet: true,
    availabilitySloMet: false,
    complianceState: "Breached",
    isInMaintenance: false,
    evaluatedAtUtc: "2026-11-30T15:00:00Z"
  }
];

const sampleWindows: MaintenanceWindowDto[] = [
  {
    id: "m-1",
    endpointId: null,
    endpointCode: null,
    endpointName: null,
    isGlobal: true,
    title: "Cluster Patch",
    reason: "Kernel security update",
    startsAtUtc: "2026-11-30T14:30:00Z",
    endsAtUtc: "2026-11-30T16:30:00Z",
    createdBy: "Platform SRE",
    isCancelled: false,
    isCurrentlyActive: true,
    status: "Active",
    createdAtUtc: "2026-11-30T14:00:00Z"
  },
  {
    id: "m-2",
    endpointId: "ep-1",
    endpointCode: "API-CORE-01",
    endpointName: "Core Gateway",
    isGlobal: false,
    title: "Tomorrow Canary Rollout",
    reason: "Canary deployment",
    startsAtUtc: "2026-12-01T10:00:00Z",
    endsAtUtc: "2026-12-01T11:00:00Z",
    createdBy: "Release Bot",
    isCancelled: false,
    isCurrentlyActive: false,
    status: "Scheduled",
    createdAtUtc: "2026-11-30T14:05:00Z"
  },
  {
    id: "m-3",
    endpointId: "ep-2",
    endpointCode: "API-AUTH-03",
    endpointName: "Identity Edge",
    isGlobal: false,
    title: "Cancelled Window",
    reason: "Deferred change",
    startsAtUtc: "2026-11-30T14:30:00Z",
    endsAtUtc: "2026-11-30T15:30:00Z",
    createdBy: "SRE",
    isCancelled: true,
    isCurrentlyActive: false,
    status: "Cancelled",
    createdAtUtc: "2026-11-30T13:00:00Z"
  }
];

describe("sloHelpers", () => {
  it("summarizes SLO portfolio compliance, average remaining budget, and peak burn rate", () => {
    const empty = summarizeSloCompliance([]);
    expect(empty.totalPolicies).toBe(0);
    expect(empty.complianceRatePct).toBe(100);
    expect(empty.avgErrorBudgetRemainingPct).toBe(100);

    const summary = summarizeSloCompliance(sampleSlos);
    expect(summary.totalPolicies).toBe(3);
    expect(summary.compliantCount).toBe(1);
    expect(summary.burningCount).toBe(1);
    expect(summary.breachedCount).toBe(1);
    expect(summary.complianceRatePct).toBe(33.3);
    expect(summary.avgErrorBudgetRemainingPct).toBe(50);
    expect(summary.peakBurnRate).toBe(12);
    expect(summary.inMaintenanceCount).toBe(1);
  });

  it("classifies burn-rate severity and formats burn rate & error budget minutes", () => {
    expect(classifyBurnSeverity(0.5, 2.0, 6.0)).toBe("nominal");
    expect(classifyBurnSeverity(2.0, 2.0, 6.0)).toBe("slow-burn");
    expect(classifyBurnSeverity(6.5, 2.0, 6.0)).toBe("fast-burn");

    expect(formatBurnRate(0)).toBe("0.00x");
    expect(formatBurnRate(3.456)).toBe("3.46x");

    expect(formatErrorBudgetMinutes(43.2)).toBe("43.2m");
    expect(formatErrorBudgetMinutes(60)).toBe("1h");
    expect(formatErrorBudgetMinutes(135)).toBe("2h 15m");
  });

  it("computes progress bar tones and partitions maintenance windows cleanly", () => {
    expect(computeBudgetBarTone(100, "Compliant")).toBe("emerald");
    expect(computeBudgetBarTone(40, "Compliant")).toBe("amber");
    expect(computeBudgetBarTone(80, "Burning")).toBe("amber");
    expect(computeBudgetBarTone(0, "Breached")).toBe("rose");

    const partitioned = partitionMaintenanceWindows(sampleWindows);
    expect(partitioned.active).toHaveLength(1);
    expect(partitioned.active[0].id).toBe("m-1");
    expect(partitioned.scheduled).toHaveLength(1);
    expect(partitioned.scheduled[0].id).toBe("m-2");
    expect(partitioned.historical).toHaveLength(1);
    expect(partitioned.historical[0].id).toBe("m-3");
  });
});
