import type {
  MaintenanceWindowDto,
  SloComplianceState,
  SloComplianceStatusDto
} from "../types/telemetry";

export type BurnRateSeverity = "nominal" | "slow-burn" | "fast-burn";

export interface SloPortfolioSummary {
  totalPolicies: number;
  compliantCount: number;
  burningCount: number;
  breachedCount: number;
  complianceRatePct: number;
  avgErrorBudgetRemainingPct: number;
  peakBurnRate: number;
  inMaintenanceCount: number;
}

export interface PartitionedMaintenanceWindows {
  active: MaintenanceWindowDto[];
  scheduled: MaintenanceWindowDto[];
  historical: MaintenanceWindowDto[];
}

export function summarizeSloCompliance(items: SloComplianceStatusDto[]): SloPortfolioSummary {
  const totalPolicies = items.length;
  if (totalPolicies === 0) {
    return {
      totalPolicies: 0,
      compliantCount: 0,
      burningCount: 0,
      breachedCount: 0,
      complianceRatePct: 100,
      avgErrorBudgetRemainingPct: 100,
      peakBurnRate: 0,
      inMaintenanceCount: 0
    };
  }

  let compliantCount = 0;
  let burningCount = 0;
  let breachedCount = 0;
  let totalRemaining = 0;
  let peakBurnRate = 0;
  let inMaintenanceCount = 0;

  for (const item of items) {
    if (item.complianceState === "Compliant") {
      compliantCount++;
    } else if (item.complianceState === "Burning") {
      burningCount++;
    } else {
      breachedCount++;
    }

    totalRemaining += Math.max(0, Math.min(100, item.errorBudgetRemainingPct));
    if (item.burnRate > peakBurnRate) {
      peakBurnRate = item.burnRate;
    }
    if (item.isInMaintenance) {
      inMaintenanceCount++;
    }
  }

  return {
    totalPolicies,
    compliantCount,
    burningCount,
    breachedCount,
    complianceRatePct: Number(((compliantCount / totalPolicies) * 100).toFixed(1)),
    avgErrorBudgetRemainingPct: Number((totalRemaining / totalPolicies).toFixed(1)),
    peakBurnRate: Number(peakBurnRate.toFixed(2)),
    inMaintenanceCount
  };
}

export function classifyBurnSeverity(
  burnRate: number,
  slowBurnThreshold: number,
  fastBurnThreshold: number
): BurnRateSeverity {
  if (burnRate >= fastBurnThreshold) {
    return "fast-burn";
  }
  if (burnRate >= slowBurnThreshold) {
    return "slow-burn";
  }
  return "nominal";
}

export function formatErrorBudgetMinutes(minutes: number): string {
  const safe = Math.max(0, minutes);
  if (safe >= 60) {
    const hours = Math.floor(safe / 60);
    const rem = Math.round(safe % 60);
    return rem > 0 ? `${hours}h ${rem}m` : `${hours}h`;
  }
  return `${safe.toFixed(1)}m`;
}

export function formatBurnRate(burnRate: number): string {
  const safe = Math.max(0, burnRate);
  return `${safe.toFixed(2)}x`;
}

export function computeBudgetBarTone(
  remainingPct: number,
  complianceState: SloComplianceState
): "emerald" | "amber" | "rose" {
  if (complianceState === "Breached" || remainingPct <= 0) {
    return "rose";
  }
  if (complianceState === "Burning" || remainingPct < 50) {
    return "amber";
  }
  return "emerald";
}

export function partitionMaintenanceWindows(
  windows: MaintenanceWindowDto[]
): PartitionedMaintenanceWindows {
  const active: MaintenanceWindowDto[] = [];
  const scheduled: MaintenanceWindowDto[] = [];
  const historical: MaintenanceWindowDto[] = [];

  for (const w of windows) {
    if (w.status === "Active" || (w.isCurrentlyActive && !w.isCancelled)) {
      active.push(w);
    } else if (w.status === "Scheduled" && !w.isCancelled) {
      scheduled.push(w);
    } else {
      historical.push(w);
    }
  }

  return { active, scheduled, historical };
}
