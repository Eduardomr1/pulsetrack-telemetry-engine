import { describe, expect, it } from "vitest";
import type { LatencyAnomaly } from "../types/telemetry";
import {
  filterActiveAnomalies,
  formatZScoreBadge,
  getAnomalySeverityMeta,
  sortAnomaliesByZScoreDesc
} from "./anomalyHelpers";

const sampleAnomalies: LatencyAnomaly[] = [
  {
    endpointId: "ep-1",
    endpointName: "Payments Gateway",
    latestLatencyMs: 420.5,
    baselineMeanMs: 110.0,
    baselineStdDevMs: 42.1,
    zScore: 7.38,
    severity: "Critical",
    sampleCount: 48,
    detectedAtUtc: "2026-12-06T12:00:00Z"
  },
  {
    endpointId: "ep-2",
    endpointName: "Auth Token Edge",
    latestLatencyMs: 185.0,
    baselineMeanMs: 95.0,
    baselineStdDevMs: 38.0,
    zScore: 2.37,
    severity: "Warning",
    sampleCount: 60,
    detectedAtUtc: "2026-12-06T12:00:00Z"
  },
  {
    endpointId: "ep-3",
    endpointName: "Core API Health",
    latestLatencyMs: 52.0,
    baselineMeanMs: 50.0,
    baselineStdDevMs: 5.0,
    zScore: 0.4,
    severity: "Normal",
    sampleCount: 60,
    detectedAtUtc: "2026-12-06T12:00:00Z"
  }
];

describe("anomalyHelpers", () => {
  it("formats Z-score badges with sign and sigma unit safely", () => {
    expect(formatZScoreBadge(3.456)).toBe("+3.46σ");
    expect(formatZScoreBadge(2)).toBe("+2.00σ");
    expect(formatZScoreBadge(0)).toBe("0.00σ");
    expect(formatZScoreBadge(-1.25)).toBe("-1.25σ");
    expect(formatZScoreBadge(Number.NaN)).toBe("0.00σ");
    expect(formatZScoreBadge(Number.POSITIVE_INFINITY)).toBe("0.00σ");
  });

  it("maps severity levels to label and theme classes", () => {
    expect(getAnomalySeverityMeta("Critical")).toEqual({
      label: "Critical Spike",
      colorClass: "text-rose",
      pillClass: "pill-critical"
    });
    expect(getAnomalySeverityMeta("Warning")).toEqual({
      label: "Warning Drift",
      colorClass: "text-amber",
      pillClass: "pill-warning"
    });
    expect(getAnomalySeverityMeta("Normal")).toEqual({
      label: "Baseline",
      colorClass: "text-emerald",
      pillClass: "pill-healthy"
    });
  });

  it("sorts anomalies by Z-score descending without mutating input", () => {
    const unsorted = [sampleAnomalies[2], sampleAnomalies[1], sampleAnomalies[0]];
    const sorted = sortAnomaliesByZScoreDesc(unsorted);

    expect(sorted.map((a) => a.endpointId)).toEqual(["ep-1", "ep-2", "ep-3"]);
    expect(unsorted.map((a) => a.endpointId)).toEqual(["ep-3", "ep-2", "ep-1"]);
  });

  it("breaks Z-score ties alphabetically by endpoint name", () => {
    const tied: LatencyAnomaly[] = [
      { ...sampleAnomalies[1], endpointId: "ep-z", endpointName: "Zeta Service", zScore: 2.5 },
      { ...sampleAnomalies[1], endpointId: "ep-a", endpointName: "Alpha Service", zScore: 2.5 }
    ];

    const sorted = sortAnomaliesByZScoreDesc(tied);
    expect(sorted.map((a) => a.endpointName)).toEqual(["Alpha Service", "Zeta Service"]);
  });

  it("filters only active Warning and Critical anomalies ordered by Z-score descending", () => {
    const active = filterActiveAnomalies([sampleAnomalies[2], sampleAnomalies[1], sampleAnomalies[0]]);
    expect(active).toHaveLength(2);
    expect(active.map((a) => a.endpointId)).toEqual(["ep-1", "ep-2"]);
  });
});
