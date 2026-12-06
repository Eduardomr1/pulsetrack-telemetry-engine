import type { AnomalySummary, TelemetryOverviewDto } from "../../types/telemetry";
import {
  filterActiveAnomalies,
  formatZScoreBadge,
  getAnomalySeverityMeta
} from "../../utils/anomalyHelpers";
import { buildPolylinePoints, classifyApdex, formatLatency } from "../../utils/telemetryFormatters";

interface Props {
  overview: TelemetryOverviewDto | null;
  anomalySummary: AnomalySummary | null;
  windowMinutes: number;
  onWindowChange: (minutes: number) => void;
  onProbeNow: (endpointId: string) => void;
  probingId: string | null;
}

export function DashboardView({
  overview,
  anomalySummary,
  windowMinutes,
  onWindowChange,
  onProbeNow,
  probingId
}: Props) {
  if (!overview) {
    return <div className="panel">Loading real-time telemetry aggregates...</div>;
  }

  const activeAnomalies = anomalySummary ? filterActiveAnomalies(anomalySummary.anomalies) : [];
  const anomalyToneClass =
    (anomalySummary?.criticalCount ?? 0) > 0
      ? "anomaly-strip-crit"
      : (anomalySummary?.warningCount ?? 0) > 0
        ? "anomaly-strip-warn"
        : "anomaly-strip-ok";

  const maxSeriesMs = Math.max(
    10,
    ...overview.latencySeries.flatMap((p) => [p.p95LatencyMs, p.avgLatencyMs, p.avgTcpConnectMs])
  );

  const p95Polyline = buildPolylinePoints(overview.latencySeries, (p) => p.p95LatencyMs, 640, 200, maxSeriesMs);
  const avgPolyline = buildPolylinePoints(overview.latencySeries, (p) => p.avgLatencyMs, 640, 200, maxSeriesMs);
  const tcpPolyline = buildPolylinePoints(overview.latencySeries, (p) => p.avgTcpConnectMs, 640, 200, maxSeriesMs);

  return (
    <div className="stack">
      <div className="section-header">
        <div>
          <h1>Telemetry Command Center</h1>
          <p className="muted">Live TCP handshake &amp; HTTP latency observability with SQL Server time-series batch ingestion.</p>
        </div>
        <div className="btn-group">
          {[15, 60, 360, 1440].map((w) => (
            <button
              key={w}
              className={`btn btn-sm ${windowMinutes === w ? "btn-primary" : "btn-ghost"}`}
              onClick={() => onWindowChange(w)}
            >
              {w < 60 ? `${w}m` : `${w / 60}h`}
            </button>
          ))}
          <a
            className="btn btn-sm btn-ghost"
            style={{ textDecoration: "none" }}
            href={`/api/v1/telemetry/export/csv?windowMinutes=${windowMinutes}`}
            download
          >
            Export CSV
          </a>
        </div>
      </div>

      <section className="kpi-grid">
        <div className="panel">
          <div className="kpi-label">Global SLA Availability</div>
          <div className="kpi-value text-emerald">{overview.globalAvailabilityPct.toFixed(2)}%</div>
          <div className="kpi-sub">
            {overview.healthyCount} Healthy &bull; {overview.degradedCount} Degraded &bull; {overview.downCount} Down
          </div>
        </div>

        <div className="panel">
          <div className="kpi-label">Latency Percentiles (P50 / P95 / P99)</div>
          <div className="kpi-value">{formatLatency(overview.globalP95LatencyMs)}</div>
          <div className="kpi-sub">
            P50: {formatLatency(overview.globalP50LatencyMs)} &bull; P99: {formatLatency(overview.globalP99LatencyMs)}
          </div>
        </div>

        <div className="panel">
          <div className="kpi-label">Active Incidents</div>
          <div className={`kpi-value ${overview.activeIncidentsCount > 0 ? "text-rose" : "text-emerald"}`}>
            {overview.activeIncidentsCount}
          </div>
          <div className="kpi-sub">Auto-opened on threshold breaches &amp; auto-resolved on recovery</div>
        </div>

        <div className="panel">
          <div className="kpi-label">SQL Batch Pipeline</div>
          <div className="kpi-value">{overview.samplesInWindow.toLocaleString()}</div>
          <div className="kpi-sub">
            Flushed: {overview.ingestionStats.totalFlushed} ({overview.ingestionStats.totalBatches} batches, last{" "}
            {overview.ingestionStats.lastBatchDurationMs.toFixed(1)} ms)
          </div>
        </div>
      </section>

      <section className={`panel anomaly-strip ${anomalyToneClass}`} aria-label="Latency Anomalies">
        <div className="anomaly-header">
          <div>
            <div className="kpi-label" style={{ marginBottom: 2 }}>Statistical Latency Anomalies (Z-Score)</div>
            {activeAnomalies.length === 0 ? (
              <div className="anomaly-headline text-emerald">
                All endpoints within baseline
                <span className="muted small" style={{ marginLeft: 8, fontWeight: 400 }}>
                  ({anomalySummary?.evaluatedEndpoints ?? 0} evaluated)
                </span>
              </div>
            ) : (
              <div className="anomaly-headline">
                {anomalySummary?.criticalCount ? (
                  <span className="pill pill-critical" style={{ marginRight: 6 }}>
                    {anomalySummary.criticalCount} Critical
                  </span>
                ) : null}
                {anomalySummary?.warningCount ? (
                  <span className="pill pill-warning" style={{ marginRight: 6 }}>
                    {anomalySummary.warningCount} Warning
                  </span>
                ) : null}
                <span className="muted small" style={{ fontWeight: 400 }}>
                  out of {anomalySummary?.evaluatedEndpoints ?? 0} evaluated endpoints
                </span>
              </div>
            )}
          </div>
        </div>

        {activeAnomalies.length > 0 && (
          <div className="anomaly-items">
            {activeAnomalies.map((item) => {
              const meta = getAnomalySeverityMeta(item.severity);
              return (
                <div key={item.endpointId} className="anomaly-chip">
                  <span className={`pill ${meta.pillClass}`}>{meta.label}</span>
                  <strong>{item.endpointName}</strong>
                  <span className={`anomaly-zscore ${meta.colorClass}`}>
                    {formatZScoreBadge(item.zScore)}
                  </span>
                  <span className="muted small">
                    {formatLatency(item.latestLatencyMs)} vs {formatLatency(item.baselineMeanMs)} ± {formatLatency(item.baselineStdDevMs)}
                  </span>
                </div>
              );
            })}
          </div>
        )}
      </section>

      <section className="panel">
        <div className="section-header" style={{ marginBottom: 10 }}>
          <h2 className="panel-title">Latency Time-Series (P95 vs. Avg vs. TCP Handshake)</h2>
          <div className="legend">
            <span><i className="dot dot-amber" />P95 Latency</span>
            <span><i className="dot dot-cyan" />Avg Total</span>
            <span><i className="dot dot-emerald" />Avg TCP Connect</span>
          </div>
        </div>

        {overview.latencySeries.length === 0 ? (
          <div className="muted">Waiting for probe buckets in selected window...</div>
        ) : (
          <>
            <svg viewBox="0 0 640 200" className="chart-svg" role="img" aria-label="Latency time series chart">
              <line x1="16" y1="186" x2="624" y2="186" stroke="#1e293b" strokeWidth="1" />
              <line x1="16" y1="100" x2="624" y2="100" stroke="#1e293b" strokeDasharray="4 4" strokeWidth="1" />
              <line x1="16" y1="14" x2="624" y2="14" stroke="#1e293b" strokeDasharray="4 4" strokeWidth="1" />
              <polyline fill="none" stroke="#f59e0b" strokeWidth="2.4" points={p95Polyline} />
              <polyline fill="none" stroke="#38bdf8" strokeWidth="2.4" points={avgPolyline} />
              <polyline fill="none" stroke="#10b981" strokeWidth="2" points={tcpPolyline} />
            </svg>
            <div className="chart-axis">
              <span>{overview.latencySeries[0]?.label} UTC</span>
              <span>Peak Scale: {formatLatency(maxSeriesMs)}</span>
              <span>{overview.latencySeries[overview.latencySeries.length - 1]?.label} UTC</span>
            </div>
          </>
        )}
      </section>

      <section className="panel">
        <h2 className="panel-title">Endpoint SLA, Percentiles &amp; Apdex Matrix</h2>
        <div className="table-wrap">
          <table className="data-table">
            <thead>
              <tr>
                <th>Code</th>
                <th>Target Service</th>
                <th>Protocol</th>
                <th>State</th>
                <th>Avail %</th>
                <th>TCP Avg</th>
                <th>P50</th>
                <th>P95</th>
                <th>P99</th>
                <th>Apdex</th>
                <th>Action</th>
              </tr>
            </thead>
            <tbody>
              {overview.endpoints.map((ep) => (
                <tr key={ep.endpointId}>
                  <td><code>{ep.code}</code></td>
                  <td>
                    <strong>{ep.name}</strong>
                    <div className="muted small">{ep.environmentTag} &bull; {ep.totalSamples} samples</div>
                  </td>
                  <td><span className={`pill pill-${ep.protocol.toLowerCase()}`}>{ep.protocol}</span></td>
                  <td><span className={`pill pill-${ep.currentHealthState.toLowerCase()}`}>{ep.currentHealthState}</span></td>
                  <td>{ep.availabilityPct.toFixed(2)}%</td>
                  <td>{formatLatency(ep.avgTcpConnectMs)}</td>
                  <td>{formatLatency(ep.p50LatencyMs)}</td>
                  <td>{formatLatency(ep.p95LatencyMs)}</td>
                  <td>{formatLatency(ep.p99LatencyMs)}</td>
                  <td>
                    <strong>{ep.apdexScore.toFixed(2)}</strong>{" "}
                    <span className="muted small">({classifyApdex(ep.apdexScore)})</span>
                  </td>
                  <td>
                    <button
                      className="btn btn-sm btn-primary"
                      disabled={probingId === ep.endpointId}
                      onClick={() => onProbeNow(ep.endpointId)}
                    >
                      {probingId === ep.endpointId ? "Probing..." : "Probe Now"}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
    </div>
  );
}
