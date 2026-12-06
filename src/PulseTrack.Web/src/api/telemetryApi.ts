import type {
  AlertChannelDto,
  AlertDispatchLogDto,
  AnomalySummary,
  CreateAlertChannelRequest,
  CreateEndpointRequest,
  CreateMaintenanceWindowRequest,
  IncidentDto,
  LiveProbeEventDto,
  MaintenanceWindowDto,
  MonitoredEndpointDto,
  SloComplianceStatusDto,
  TelemetryOverviewDto,
  UpsertSloPolicyRequest
} from "../types/telemetry";

const API_BASE = (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/$/, "") ?? "";

async function requestJson<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(`${API_BASE}${path}`, {
    headers: { "Content-Type": "application/json", ...(init?.headers ?? {}) },
    ...init
  });

  if (!res.ok) {
    let message = `Request failed with HTTP ${res.status}`;
    try {
      const problem = await res.json();
      if (problem.errors && typeof problem.errors === "object") {
        message = Object.entries(problem.errors)
          .map(([k, v]) => `${k}: ${Array.isArray(v) ? v.join(", ") : String(v)}`)
          .join(" | ");
      } else if (problem.detail) {
        message = problem.detail;
      } else if (problem.title) {
        message = problem.title;
      }
    } catch {
      // keep fallback HTTP error
    }
    throw new Error(message);
  }

  if (res.status === 204) {
    return undefined as T;
  }

  return (await res.json()) as T;
}

export function fetchLatencyAnomalies(windowHours = 24, zThreshold = 2.0): Promise<AnomalySummary> {
  const params = new URLSearchParams({
    windowHours: String(windowHours),
    zThreshold: String(zThreshold)
  });
  return requestJson<AnomalySummary>(`/api/v1/telemetry/anomalies?${params.toString()}`);
}

export const telemetryApi = {
  getOverview: (windowMinutes: number) =>
    requestJson<TelemetryOverviewDto>(`/api/v1/telemetry/overview?windowMinutes=${windowMinutes}`),

  fetchLatencyAnomalies,

  getRecentSamples: (limit = 60) =>
    requestJson<LiveProbeEventDto[]>(`/api/v1/telemetry/samples/recent?limit=${limit}`),

  getEndpoints: () => requestJson<MonitoredEndpointDto[]>("/api/v1/endpoints"),

  createEndpoint: (payload: CreateEndpointRequest) =>
    requestJson<MonitoredEndpointDto>("/api/v1/endpoints", {
      method: "POST",
      body: JSON.stringify(payload)
    }),

  updateEndpoint: (id: string, endpoint: MonitoredEndpointDto, isEnabled: boolean) =>
    requestJson<MonitoredEndpointDto>(`/api/v1/endpoints/${id}`, {
      method: "PUT",
      body: JSON.stringify({
        name: endpoint.name,
        target: endpoint.target,
        port: endpoint.port,
        expectedStatusCode: endpoint.expectedStatusCode,
        timeoutMs: endpoint.timeoutMs,
        intervalSeconds: endpoint.intervalSeconds,
        degradedThresholdMs: endpoint.degradedThresholdMs,
        consecutiveFailureThreshold: endpoint.consecutiveFailureThreshold,
        environmentTag: endpoint.environmentTag,
        regionTag: endpoint.regionTag,
        isEnabled
      })
    }),

  deleteEndpoint: (id: string) =>
    requestJson<void>(`/api/v1/endpoints/${id}`, { method: "DELETE" }),

  probeNow: (id: string) =>
    requestJson<LiveProbeEventDto>(`/api/v1/endpoints/${id}/probe`, { method: "POST" }),

  getIncidents: (status?: string) =>
    requestJson<IncidentDto[]>(`/api/v1/incidents${status ? `?status=${encodeURIComponent(status)}` : ""}`),

  acknowledgeIncident: (id: string, acknowledgedBy: string) =>
    requestJson<IncidentDto>(`/api/v1/incidents/${id}/acknowledge`, {
      method: "POST",
      body: JSON.stringify({ acknowledgedBy })
    }),

  resolveIncident: (id: string, resolutionNote: string) =>
    requestJson<IncidentDto>(`/api/v1/incidents/${id}/resolve`, {
      method: "POST",
      body: JSON.stringify({ resolutionNote })
    }),

  getAlertChannels: () => requestJson<AlertChannelDto[]>("/api/v1/alerts/channels"),

  createAlertChannel: (payload: CreateAlertChannelRequest) =>
    requestJson<AlertChannelDto>("/api/v1/alerts/channels", {
      method: "POST",
      body: JSON.stringify(payload)
    }),

  toggleAlertChannel: (id: string, isEnabled?: boolean) =>
    requestJson<AlertChannelDto>(`/api/v1/alerts/channels/${id}/toggle`, {
      method: "PATCH",
      body: JSON.stringify(isEnabled === undefined ? {} : { isEnabled })
    }),

  deleteAlertChannel: (id: string) =>
    requestJson<void>(`/api/v1/alerts/channels/${id}`, { method: "DELETE" }),

  sendTestAlert: (id: string) =>
    requestJson<AlertDispatchLogDto>(`/api/v1/alerts/channels/${id}/test`, { method: "POST" }),

  getAlertDispatches: (channelId?: string, limit = 60) => {
    const params = new URLSearchParams({ limit: String(limit) });
    if (channelId) {
      params.set("channelId", channelId);
    }
    return requestJson<AlertDispatchLogDto[]>(`/api/v1/alerts/dispatches?${params.toString()}`);
  },

  getSloStatus: (endpointId?: string) => {
    const query = endpointId ? `?endpointId=${encodeURIComponent(endpointId)}` : "";
    return requestJson<SloComplianceStatusDto[]>(`/api/v1/slo/status${query}`);
  },

  upsertSloPolicy: (endpointId: string, payload: UpsertSloPolicyRequest) =>
    requestJson<SloComplianceStatusDto>(`/api/v1/slo/policies/${endpointId}`, {
      method: "PUT",
      body: JSON.stringify(payload)
    }),

  getMaintenanceWindows: (includePast = true, includeCancelled = true) => {
    const params = new URLSearchParams({
      includePast: String(includePast),
      includeCancelled: String(includeCancelled)
    });
    return requestJson<MaintenanceWindowDto[]>(`/api/v1/maintenance?${params.toString()}`);
  },

  createMaintenanceWindow: (payload: CreateMaintenanceWindowRequest) =>
    requestJson<MaintenanceWindowDto>("/api/v1/maintenance", {
      method: "POST",
      body: JSON.stringify(payload)
    }),

  cancelMaintenanceWindow: (id: string) =>
    requestJson<MaintenanceWindowDto>(`/api/v1/maintenance/${id}/cancel`, {
      method: "POST"
    })
};
