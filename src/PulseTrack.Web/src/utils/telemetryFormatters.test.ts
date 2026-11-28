import { describe, expect, it } from "vitest";
import { buildPolylinePoints, classifyApdex, filterLiveSamples, formatLatency } from "./telemetryFormatters";
import type { LiveProbeEventDto, TimeSeriesPointDto } from "../types/telemetry";

describe("telemetryFormatters", () => {
  it("formats sub-second and multi-second latencies cleanly", () => {
    expect(formatLatency(null)).toBe("—");
    expect(formatLatency(42.34)).toBe("42.3 ms");
    expect(formatLatency(1450)).toBe("1.45 s");
  });

  it("classifies Apdex tiers per SRE standard", () => {
    expect(classifyApdex(0.98)).toBe("Excellent");
    expect(classifyApdex(0.89)).toBe("Good");
    expect(classifyApdex(0.75)).toBe("Fair");
    expect(classifyApdex(0.5)).toBe("Poor");
  });

  it("computes bounded SVG polyline coordinates", () => {
    const pts: TimeSeriesPointDto[] = [
      { bucketUtc: "2026-11-28T10:00:00Z", label: "10:00", sampleCount: 5, successRatePct: 100, avgLatencyMs: 50, p95LatencyMs: 100, avgTcpConnectMs: 5 },
      { bucketUtc: "2026-11-28T10:05:00Z", label: "10:05", sampleCount: 5, successRatePct: 100, avgLatencyMs: 100, p95LatencyMs: 200, avgTcpConnectMs: 10 }
    ];
    const poly = buildPolylinePoints(pts, (p) => p.p95LatencyMs, 200, 100, 200);
    expect(poly.split(" ")).toHaveLength(2);
    expect(poly).toContain("16.0,");
    expect(poly).toContain("184.0,14.0");
  });

  it("filters live probe stream by protocol, failures, and search text", () => {
    const samples: LiveProbeEventDto[] = [
      {
        endpointId: "1", endpointCode: "TCP-SQL-01", endpointName: "SQL Socket", protocol: "Tcp",
        recordedAtUtc: "2026-11-28T10:00:00Z", isSuccess: true, statusCode: null,
        dnsLookupMs: 0.3, tcpConnectMs: 2.1, ttfbMs: 0, totalLatencyMs: 2.4, responseBytes: 0,
        errorCategory: "None", errorMessage: null, healthState: "Healthy", workerNode: "worker-1"
      },
      {
        endpointId: "2", endpointCode: "API-PAY-02", endpointName: "Payments API", protocol: "Http",
        recordedAtUtc: "2026-11-28T10:01:00Z", isSuccess: false, statusCode: 503,
        dnsLookupMs: 1.2, tcpConnectMs: 5.5, ttfbMs: 310, totalLatencyMs: 320, responseBytes: 120,
        errorCategory: "HttpStatusMismatch", errorMessage: "HTTP 503", healthState: "Degraded", workerNode: "worker-2"
      }
    ];

    expect(filterLiveSamples(samples, "Tcp", false, "")).toHaveLength(1);
    expect(filterLiveSamples(samples, "", true, "payments")).toHaveLength(1);
    expect(filterLiveSamples(samples, "Tcp", true, "")).toHaveLength(0);
  });
});
