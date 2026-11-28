import type { AlertChannelType, AlertDispatchLogDto } from "../types/telemetry";

export interface DispatchSummaryStats {
  total: number;
  succeeded: number;
  failed: number;
  successRatePct: number;
  avgLatencyMs: number;
}

export function buildSimulatorTargetUrl(channelType: AlertChannelType, baseUrl = "http://localhost:5150"): string {
  const cleanBase = baseUrl.replace(/\/$/, "");
  const slug =
    channelType === "Slack"
      ? "slack"
      : channelType === "Discord"
        ? "discord"
        : "webhook";
  return `${cleanBase}/api/v1/alerts/simulator/${slug}`;
}

export function summarizeDispatchStats(logs: AlertDispatchLogDto[]): DispatchSummaryStats {
  const total = logs.length;
  if (total === 0) {
    return {
      total: 0,
      succeeded: 0,
      failed: 0,
      successRatePct: 100,
      avgLatencyMs: 0
    };
  }

  const succeeded = logs.filter((l) => l.succeeded).length;
  const failed = total - succeeded;
  const totalLatency = logs.reduce((acc, item) => acc + Math.max(0, item.durationMs), 0);

  return {
    total,
    succeeded,
    failed,
    successRatePct: Number(((succeeded / total) * 100).toFixed(1)),
    avgLatencyMs: Number((totalLatency / total).toFixed(1))
  };
}

export function filterDispatchLogs(
  logs: AlertDispatchLogDto[],
  eventFilter: string,
  outcomeFilter: "all" | "succeeded" | "failed",
  search: string
): AlertDispatchLogDto[] {
  const term = search.trim().toLowerCase();
  return logs.filter((log) => {
    if (eventFilter && log.eventType !== eventFilter) {
      return false;
    }
    if (outcomeFilter === "succeeded" && !log.succeeded) {
      return false;
    }
    if (outcomeFilter === "failed" && log.succeeded) {
      return false;
    }
    if (term) {
      const hay = `${log.channelName} ${log.channelType} ${log.eventType} ${log.httpStatusCode ?? ""} ${log.payloadJson}`.toLowerCase();
      if (!hay.includes(term)) {
        return false;
      }
    }
    return true;
  });
}

export function formatSignatureShort(signature: string): string {
  const clean = signature.trim();
  if (clean.length <= 22) {
    return clean || "—";
  }
  return `${clean.slice(0, 15)}…${clean.slice(-6)}`;
}

export function formatPrettyJson(rawJson: string): string {
  try {
    return JSON.stringify(JSON.parse(rawJson), null, 2);
  } catch {
    return rawJson;
  }
}
