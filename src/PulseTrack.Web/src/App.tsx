import { useCallback, useEffect, useRef, useState } from "react";
import { telemetryApi } from "./api/telemetryApi";
import { DashboardView } from "./features/dashboard/DashboardView";
import { EndpointsView } from "./features/endpoints/EndpointsView";
import { IncidentsView } from "./features/incidents/IncidentsView";
import { LiveStreamView } from "./features/stream/LiveStreamView";
import { createTelemetryStream, type StreamConnectionStatus } from "./realtime/signalRClient";
import type {
  CreateEndpointRequest,
  IncidentDto,
  LiveProbeEventDto,
  MonitoredEndpointDto,
  TelemetryOverviewDto
} from "./types/telemetry";

type TabKey = "dashboard" | "endpoints" | "stream" | "incidents";

export function App() {
  const [activeTab, setActiveTab] = useState<TabKey>("dashboard");
  const [windowMinutes, setWindowMinutes] = useState(60);
  const [overview, setOverview] = useState<TelemetryOverviewDto | null>(null);
  const [endpoints, setEndpoints] = useState<MonitoredEndpointDto[]>([]);
  const [incidents, setIncidents] = useState<IncidentDto[]>([]);
  const [liveSamples, setLiveSamples] = useState<LiveProbeEventDto[]>([]);
  const [streamStatus, setStreamStatus] = useState<StreamConnectionStatus>("connecting");
  const [streamPaused, setStreamPaused] = useState(false);
  const [probingId, setProbingId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const pausedRef = useRef(streamPaused);
  pausedRef.current = streamPaused;

  const loadSnapshot = useCallback(async (winMinutes: number) => {
    try {
      setError(null);
      const [ov, eps, incs, recent] = await Promise.all([
        telemetryApi.getOverview(winMinutes),
        telemetryApi.getEndpoints(),
        telemetryApi.getIncidents(),
        telemetryApi.getRecentSamples(80)
      ]);
      setOverview(ov);
      setEndpoints(eps);
      setIncidents(incs);
      setLiveSamples(recent);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to load telemetry snapshot.");
    }
  }, []);

  useEffect(() => {
    void loadSnapshot(windowMinutes);
  }, [loadSnapshot, windowMinutes]);

  useEffect(() => {
    const connection = createTelemetryStream({
      onStatusChange: setStreamStatus,
      onProbeSample: (sample) => {
        if (!pausedRef.current) {
          setLiveSamples((prev) => [sample, ...prev].slice(0, 200));
        }
        setEndpoints((prev) =>
          prev.map((ep) =>
            ep.id === sample.endpointId
              ? {
                  ...ep,
                  currentHealthState: sample.healthState as MonitoredEndpointDto["currentHealthState"],
                  lastLatencyMs: sample.totalLatencyMs,
                  lastProbedAtUtc: sample.recordedAtUtc
                }
              : ep
          )
        );
      },
      onIncidentUpdate: (incident) => {
        setIncidents((prev) => {
          const exists = prev.some((i) => i.id === incident.id);
          return exists ? prev.map((i) => (i.id === incident.id ? incident : i)) : [incident, ...prev];
        });
      },
      onBatchFlush: (stats) => {
        setOverview((prev) =>
          prev
            ? {
                ...prev,
                ingestionStats: {
                  ...prev.ingestionStats,
                  totalFlushed: stats.totalFlushed,
                  currentQueueDepth: stats.queueDepth,
                  lastBatchDurationMs: stats.flushDurationMs,
                  lastFlushedAtUtc: stats.flushedAtUtc,
                  totalBatches: prev.ingestionStats.totalBatches + 1
                }
              }
            : prev
        );
      }
    });

    connection
      .start()
      .then(() => setStreamStatus("connected"))
      .catch(() => setStreamStatus("disconnected"));

    return () => {
      void connection.stop();
    };
  }, []);

  async function handleProbeNow(endpointId: string) {
    setProbingId(endpointId);
    setError(null);
    try {
      await telemetryApi.probeNow(endpointId);
      await loadSnapshot(windowMinutes);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Probe execution failed.");
    } finally {
      setProbingId(null);
    }
  }

  async function handleCreateEndpoint(req: CreateEndpointRequest) {
    setError(null);
    try {
      await telemetryApi.createEndpoint(req);
      await loadSnapshot(windowMinutes);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to create endpoint.");
    }
  }

  async function handleToggleEndpoint(ep: MonitoredEndpointDto) {
    setError(null);
    try {
      await telemetryApi.updateEndpoint(ep.id, ep, !ep.isEnabled);
      await loadSnapshot(windowMinutes);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to update endpoint.");
    }
  }

  async function handleDeleteEndpoint(id: string) {
    setError(null);
    try {
      await telemetryApi.deleteEndpoint(id);
      await loadSnapshot(windowMinutes);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to delete endpoint.");
    }
  }

  async function handleAcknowledge(id: string, operator: string) {
    setError(null);
    try {
      await telemetryApi.acknowledgeIncident(id, operator);
      await loadSnapshot(windowMinutes);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to acknowledge incident.");
    }
  }

  async function handleResolve(id: string, note: string) {
    setError(null);
    try {
      await telemetryApi.resolveIncident(id, note);
      await loadSnapshot(windowMinutes);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to resolve incident.");
    }
  }

  return (
    <div className="shell">
      <aside className="sidebar">
        <div className="brand">
          <div className="brand-title">PULSETRACK v2</div>
          <div className="brand-sub">API &amp; Socket Telemetry Engine</div>
        </div>

        <nav className="nav">
          <button className={`nav-btn ${activeTab === "dashboard" ? "active" : ""}`} onClick={() => setActiveTab("dashboard")}>
            Command Center
          </button>
          <button className={`nav-btn ${activeTab === "endpoints" ? "active" : ""}`} onClick={() => setActiveTab("endpoints")}>
            Endpoints ({endpoints.length})
          </button>
          <button className={`nav-btn ${activeTab === "stream" ? "active" : ""}`} onClick={() => setActiveTab("stream")}>
            Live Firehose ({liveSamples.length})
          </button>
          <button className={`nav-btn ${activeTab === "incidents" ? "active" : ""}`} onClick={() => setActiveTab("incidents")}>
            Incidents ({incidents.filter((i) => i.status !== "Resolved").length})
          </button>
        </nav>

        <div className="sidebar-status">
          <span className={`signal-dot signal-${streamStatus}`} />
          <span>SignalR: {streamStatus}</span>
        </div>
      </aside>

      <main className="main">
        {error && (
          <div className="alert-error" role="alert">
            <span>{error}</span>
            <button className="btn btn-sm btn-ghost" onClick={() => setError(null)}>Dismiss</button>
          </div>
        )}

        {activeTab === "dashboard" && (
          <DashboardView
            overview={overview}
            windowMinutes={windowMinutes}
            onWindowChange={setWindowMinutes}
            onProbeNow={handleProbeNow}
            probingId={probingId}
          />
        )}

        {activeTab === "endpoints" && (
          <EndpointsView
            endpoints={endpoints}
            probingId={probingId}
            onCreate={handleCreateEndpoint}
            onToggle={handleToggleEndpoint}
            onDelete={handleDeleteEndpoint}
            onProbeNow={handleProbeNow}
          />
        )}

        {activeTab === "stream" && (
          <LiveStreamView
            samples={liveSamples}
            isPaused={streamPaused}
            onTogglePause={() => setStreamPaused((p) => !p)}
          />
        )}

        {activeTab === "incidents" && (
          <IncidentsView
            incidents={incidents}
            onAcknowledge={handleAcknowledge}
            onResolve={handleResolve}
          />
        )}
      </main>
    </div>
  );
}
