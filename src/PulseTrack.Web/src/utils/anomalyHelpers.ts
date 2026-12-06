import type { AnomalySeverity, LatencyAnomaly } from "../types/telemetry";

export interface AnomalySeverityMeta {
  label: string;
  colorClass: string;
  pillClass: string;
}

export function formatZScoreBadge(zScore: number): string {
  if (!Number.isFinite(zScore)) {
    return "0.00σ";
  }
  const sign = zScore > 0 ? "+" : "";
  return `${sign}${zScore.toFixed(2)}σ`;
}

export function getAnomalySeverityMeta(severity: AnomalySeverity): AnomalySeverityMeta {
  switch (severity) {
    case "Critical":
      return {
        label: "Critical Spike",
        colorClass: "text-rose",
        pillClass: "pill-critical"
      };
    case "Warning":
      return {
        label: "Warning Drift",
        colorClass: "text-amber",
        pillClass: "pill-warning"
      };
    default:
      return {
        label: "Baseline",
        colorClass: "text-emerald",
        pillClass: "pill-healthy"
      };
  }
}

export function sortAnomaliesByZScoreDesc(anomalies: readonly LatencyAnomaly[]): LatencyAnomaly[] {
  return [...anomalies].sort((a, b) => {
    if (b.zScore !== a.zScore) {
      return b.zScore - a.zScore;
    }
    return a.endpointName.localeCompare(b.endpointName);
  });
}

export function filterActiveAnomalies(anomalies: readonly LatencyAnomaly[]): LatencyAnomaly[] {
  return sortAnomaliesByZScoreDesc(
    anomalies.filter((item) => item.severity === "Warning" || item.severity === "Critical")
  );
}
