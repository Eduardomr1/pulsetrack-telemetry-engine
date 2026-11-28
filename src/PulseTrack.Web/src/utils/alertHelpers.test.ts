import { describe, expect, it } from "vitest";
import {
  buildSimulatorTargetUrl,
  filterDispatchLogs,
  formatPrettyJson,
  formatSignatureShort,
  summarizeDispatchStats
} from "./alertHelpers";
import type { AlertDispatchLogDto } from "../types/telemetry";

const sampleLogs: AlertDispatchLogDto[] = [
  {
    id: 1,
    alertChannelId: "ch-1",
    channelName: "SRE Slack Simulator",
    channelType: "Slack",
    incidentId: "inc-1",
    eventType: "incident.opened",
    payloadJson: "{\"text\":\"[CRITICAL] Endpoint Down\"}",
    signatureHeader: "sha256=9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08",
    httpStatusCode: 202,
    succeeded: true,
    durationMs: 14.2,
    dispatchedAtUtc: "2026-11-28T18:00:00Z"
  },
  {
    id: 2,
    alertChannelId: "ch-2",
    channelName: "Discord Ops",
    channelType: "Discord",
    incidentId: null,
    eventType: "alert.test",
    payloadJson: "{\"embeds\":[{\"title\":\"Test\"}]}",
    signatureHeader: "sha256=abcdef1234567890abcdef1234567890abcdef1234567890abcdef1234567890",
    httpStatusCode: 500,
    succeeded: false,
    durationMs: 45.8,
    dispatchedAtUtc: "2026-11-28T18:01:00Z"
  }
];

describe("alertHelpers", () => {
  it("builds built-in simulator URLs per alert channel type", () => {
    expect(buildSimulatorTargetUrl("Slack", "http://localhost:5150/")).toBe(
      "http://localhost:5150/api/v1/alerts/simulator/slack"
    );
    expect(buildSimulatorTargetUrl("Discord", "http://localhost:5150")).toBe(
      "http://localhost:5150/api/v1/alerts/simulator/discord"
    );
    expect(buildSimulatorTargetUrl("GenericWebhook", "http://api:8080")).toBe(
      "http://api:8080/api/v1/alerts/simulator/webhook"
    );
  });

  it("summarizes dispatch success rate and average webhook latency", () => {
    const empty = summarizeDispatchStats([]);
    expect(empty.total).toBe(0);
    expect(empty.successRatePct).toBe(100);

    const stats = summarizeDispatchStats(sampleLogs);
    expect(stats.total).toBe(2);
    expect(stats.succeeded).toBe(1);
    expect(stats.failed).toBe(1);
    expect(stats.successRatePct).toBe(50);
    expect(stats.avgLatencyMs).toBe(30);
  });

  it("filters dispatch logs by event type, delivery outcome, and search text", () => {
    expect(filterDispatchLogs(sampleLogs, "incident.opened", "all", "")).toHaveLength(1);
    expect(filterDispatchLogs(sampleLogs, "", "failed", "")).toHaveLength(1);
    expect(filterDispatchLogs(sampleLogs, "", "succeeded", "slack")).toHaveLength(1);
    expect(filterDispatchLogs(sampleLogs, "alert.test", "succeeded", "")).toHaveLength(0);
  });

  it("shortens HMAC-SHA256 signatures and pretty-prints JSON payloads safely", () => {
    const shortSig = formatSignatureShort(sampleLogs[0].signatureHeader);
    expect(shortSig).toContain("sha256=");
    expect(shortSig).toContain("…");
    expect(shortSig.endsWith("f00a08")).toBe(true);

    expect(formatPrettyJson("{\"a\":1}")).toContain("\n  \"a\": 1\n");
    expect(formatPrettyJson("not-json")).toBe("not-json");
  });
});
