import { useCallback, useEffect, useRef, useState } from "react";
import { telemetryApi } from "./api/telemetryApi";
import { AlertsView } from "./features/alerts/AlertsView";
import { DashboardView } from "./features/dashboard/DashboardView";
import { EndpointsView } from "./features/endpoints/EndpointsView";
import { IncidentsView } from "./features/incidents/IncidentsView";
import { SloComplianceView } from "./features/slo/SloComplianceView";
import { LiveStreamView } from "./features/stream/LiveStreamView";
import { createTelemetryStream, type StreamConnectionStatus } from "./realtime/signalRClient";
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
} from "./types/telemetry";

type TabKey = "dashboard" | "endpoints" | "stream" | "incidents" | "alerts" | "slo";

export function App() {
  const [activeTab, setActiveTab] = useState<TabKey>("dashboard");
  const [windowMinutes, setWindowMinutes] = useState(60);
  const [overview, setOverview] = useState<TelemetryOverviewDto | null>(null);
  const [anomalySummary, setAnomalySummary] = useState<AnomalySummary | null>(null);
  const [endpoints, setEndpoints] = useState<MonitoredEndpointDto[]>([]);
  const [incidents, setIncidents] = useState<IncidentDto[]>([]);
  const [liveSamples, setLiveSamples] = useState<LiveProbeEventDto[]>([]);
  const [alertChannels, setAlertChannels] = useState<AlertChannelDto[]>([]);
  const [alertDispatches, setAlertDispatches] = useState<AlertDispatchLogDto[]>([]);
  const [sloStatuses, setSloStatuses] = useState<SloComplianceStatusDto[]>([]);
  const [maintenanceWindows, setMaintenanceWindows] = useState<MaintenanceWindowDto[]>([]);
  const [streamStatus, setStreamStatus] = useState<StreamConnectionStatus>("connecting");
  const [streamPaused, setStreamPaused] = useState(false);
  const [probingId, setProbingId] = useState<string | null>(null);
  const [testingChannelId, setTestingChannelId] = useState<string | null>(null);
  const [savingPolicy, setSavingPolicy] = useState(false);
  const [savingMaintenance, setSavingMaintenance] = useState(false);
  const [cancellingWindowId, setCancellingWindowId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const pausedRef = useRef(streamPaused);
  pausedRef.current = streamPaused;

  const loadAlerts = useCallback(async () => {
    const [channels, dispatches] = await Promise.all([
      telemetryApi.getAlertChannels(),
      telemetryApi.getAlertDispatches(undefined, 80)
    ]);
    setAlertChannels(channels);
    setAlertDispatches(dispatches);
  }, []);

  const loadSloAndMaintenance = useCallback(async () => {
    const [slos, windows] = await Promise.all([
      telemetryApi.getSloStatus(),
      telemetryApi.getMaintenanceWindows(true, true)
    ]);
    setSloStatuses(slos);
    setMaintenanceWindows(windows);
  }, []);

  const loadSnapshot = useCallback(async (winMinutes: number) => {
    try {
      setError(null);
      const windowHours = Math.max(1, Math.ceil(winMinutes / 60));
      const [ov, anomalies, eps, incs, recent, channels, dispatches, slos, windows] = await Promise.all([
        telemetryApi.getOverview(winMinutes),
        telemetryApi.fetchLatencyAnomalies(windowHours, 2.0),
        telemetryApi.getEndpoints(),
        telemetryApi.getIncidents(),
        telemetryApi.getRecentSamples(80),
        telemetryApi.getAlertChannels(),
        telemetryApi.getAlertDispatches(undefined, 80),
        telemetryApi.getSloStatus(),
        telemetryApi.getMaintenanceWindows(true, true)
      ]);
      setOverview(ov);
      setAnomalySummary(anomalies);
      setEndpoints(eps);
      setIncidents(incs);
      setLiveSamples(recent);
      setAlertChannels(channels);
      setAlertDispatches(dispatches);
      setSloStatuses(slos);
      setMaintenanceWindows(windows);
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
        void loadAlerts().catch(() => {
          // ignore background refresh errors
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
  }, [loadAlerts]);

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

  async function handleCreateAlertChannel(req: CreateAlertChannelRequest) {
    setError(null);
    try {
      await telemetryApi.createAlertChannel(req);
      await loadAlerts();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to create alert channel.");
    }
  }

  async function handleToggleAlertChannel(channel: AlertChannelDto) {
    setError(null);
    try {
      await telemetryApi.toggleAlertChannel(channel.id, !channel.isEnabled);
      await loadAlerts();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to toggle alert channel.");
    }
  }

  async function handleDeleteAlertChannel(id: string) {
    setError(null);
    try {
      await telemetryApi.deleteAlertChannel(id);
      await loadAlerts();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to delete alert channel.");
    }
  }

  async function handleSendTestAlert(id: string) {
    setTestingChannelId(id);
    setError(null);
    try {
      await telemetryApi.sendTestAlert(id);
      await loadAlerts();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to dispatch test alert.");
    } finally {
      setTestingChannelId(null);
    }
  }

  async function handleRefreshDispatches() {
    setError(null);
    try {
      await loadAlerts();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to refresh alert dispatches.");
    }
  }

  async function handleUpsertSloPolicy(endpointId: string, req: UpsertSloPolicyRequest) {
    setSavingPolicy(true);
    setError(null);
    try {
      await telemetryApi.upsertSloPolicy(endpointId, req);
      await loadSloAndMaintenance();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to save SLO policy.");
    } finally {
      setSavingPolicy(false);
    }
  }

  async function handleCreateMaintenanceWindow(req: CreateMaintenanceWindowRequest) {
    setSavingMaintenance(true);
    setError(null);
    try {
      await telemetryApi.createMaintenanceWindow(req);
      await loadSloAndMaintenance();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to schedule maintenance window.");
    } finally {
      setSavingMaintenance(false);
    }
  }

  async function handleCancelMaintenanceWindow(id: string) {
    setCancellingWindowId(id);
    setError(null);
    try {
      await telemetryApi.cancelMaintenanceWindow(id);
      await loadSloAndMaintenance();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to cancel maintenance window.");
    } finally {
      setCancellingWindowId(null);
    }
  }

  async function handleRefreshSlo() {
    setError(null);
    try {
      await loadSloAndMaintenance();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to refresh SLO compliance.");
    }
  }

  return (
    <div className="shell">
      <aside className="sidebar">
        <div className="brand">
          <div className="brand-mark">PT</div>
          <div>
            <div className="brand-title">PULSETRACK</div>
            <div className="brand-sub">TELEMETRY ENGINE v2</div>
          </div>
        </div>

        <nav className="nav">
          <button className={`nav-btn ${activeTab === "dashboard" ? "active" : ""}`} onClick={() => setActiveTab("dashboard")}>
            <span className="nav-btn-left">
              <span className="nav-indicator" />
              <span>Command Center</span>
            </span>
          </button>
          <button className={`nav-btn ${activeTab === "endpoints" ? "active" : ""}`} onClick={() => setActiveTab("endpoints")}>
            <span className="nav-btn-left">
              <span className="nav-indicator" />
              <span>Endpoints</span>
            </span>
            <span className="nav-badge">{endpoints.length}</span>
          </button>
          <button className={`nav-btn ${activeTab === "stream" ? "active" : ""}`} onClick={() => setActiveTab("stream")}>
            <span className="nav-btn-left">
              <span className="nav-indicator" />
              <span>Live Firehose</span>
            </span>
            <span className={`nav-badge ${streamStatus === "connected" ? "nav-badge-live" : ""}`}>
              {streamStatus === "connected" ? "LIVE" : liveSamples.length}
            </span>
          </button>
          <button className={`nav-btn ${activeTab === "incidents" ? "active" : ""}`} onClick={() => setActiveTab("incidents")}>
            <span className="nav-btn-left">
              <span className="nav-indicator" />
              <span>Incidents</span>
            </span>
            <span className={`nav-badge ${incidents.filter((i) => i.status !== "Resolved").length > 0 ? "nav-badge-warn" : ""}`}>
              {incidents.filter((i) => i.status !== "Resolved").length}
            </span>
          </button>
          <button className={`nav-btn ${activeTab === "alerts" ? "active" : ""}`} onClick={() => setActiveTab("alerts")}>
            <span className="nav-btn-left">
              <span className="nav-indicator" />
              <span>Alerts</span>
            </span>
            <span className="nav-badge">{alertChannels.filter((c) => c.isEnabled).length}</span>
          </button>
          <button className={`nav-btn ${activeTab === "slo" ? "active" : ""}`} onClick={() => setActiveTab("slo")}>
            <span className="nav-btn-left">
              <span className="nav-indicator" />
              <span>SLO &amp; Maintenance</span>
            </span>
            <span className="nav-badge">{sloStatuses.length}</span>
          </button>
        </nav>

        <div className="sidebar-status-card">
          <div className="sidebar-status">
            <span className={`signal-dot signal-${streamStatus}`} />
            <span>SignalR: {streamStatus}</span>
          </div>
          <div className="sidebar-status-meta">
            {endpoints.length} targets · {liveSamples.length} buffered
          </div>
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
            anomalySummary={anomalySummary}
            sloStatuses={sloStatuses}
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

        {activeTab === "alerts" && (
          <AlertsView
            channels={alertChannels}
            dispatches={alertDispatches}
            testingChannelId={testingChannelId}
            onCreateChannel={handleCreateAlertChannel}
            onToggleChannel={handleToggleAlertChannel}
            onDeleteChannel={handleDeleteAlertChannel}
            onSendTestAlert={handleSendTestAlert}
            onRefreshDispatches={handleRefreshDispatches}
          />
        )}

        {activeTab === "slo" && (
          <SloComplianceView
            statuses={sloStatuses}
            endpoints={endpoints}
            maintenanceWindows={maintenanceWindows}
            savingPolicy={savingPolicy}
            savingMaintenance={savingMaintenance}
            cancellingWindowId={cancellingWindowId}
            onUpsertPolicy={handleUpsertSloPolicy}
            onCreateMaintenance={handleCreateMaintenanceWindow}
            onCancelMaintenance={handleCancelMaintenanceWindow}
            onRefresh={handleRefreshSlo}
          />
        )}
      </main>
    </div>
  );
}
