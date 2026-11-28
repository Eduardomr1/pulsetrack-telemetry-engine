import { useState } from "react";
import type { LiveProbeEventDto } from "../../types/telemetry";
import { filterLiveSamples, formatLatency } from "../../utils/telemetryFormatters";

interface Props {
  samples: LiveProbeEventDto[];
  isPaused: boolean;
  onTogglePause: () => void;
}

export function LiveStreamView({ samples, isPaused, onTogglePause }: Props) {
  const [protocolFilter, setProtocolFilter] = useState("");
  const [onlyFailures, setOnlyFailures] = useState(false);
  const [search, setSearch] = useState("");

  const filtered = filterLiveSamples(samples, protocolFilter, onlyFailures, search);

  return (
    <div className="stack">
      <div className="section-header">
        <div>
          <h1>Live SignalR Telemetry Firehose</h1>
          <p className="muted">Sub-millisecond DNS, TCP handshake, TTFB, and HTTP status frames streamed over WebSockets.</p>
        </div>
        <button className={`btn ${isPaused ? "btn-primary" : "btn-ghost"}`} onClick={onTogglePause}>
          {isPaused ? "Resume Stream" : "Pause Stream"}
        </button>
      </div>

      <div className="panel toolbar">
        <input
          className="input"
          placeholder="Filter by code, service, worker, error..."
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
        <select className="select" value={protocolFilter} onChange={(e) => setProtocolFilter(e.target.value)}>
          <option value="">All Protocols</option>
          <option value="Http">HTTP</option>
          <option value="Https">HTTPS</option>
          <option value="Tcp">TCP</option>
        </select>
        <label className="checkbox-label">
          <input type="checkbox" checked={onlyFailures} onChange={(e) => setOnlyFailures(e.target.checked)} />
          Failures only
        </label>
        <span className="muted small" style={{ marginLeft: "auto" }}>
          Showing {filtered.length} buffered events
        </span>
      </div>

      <div className="panel table-wrap">
        <table className="data-table mono-table">
          <thead>
            <tr>
              <th>Time (UTC)</th>
              <th>Endpoint</th>
              <th>Proto</th>
              <th>Result</th>
              <th>DNS</th>
              <th>TCP</th>
              <th>TTFB</th>
              <th>Total</th>
              <th>Worker</th>
            </tr>
          </thead>
          <tbody>
            {filtered.map((s, i) => (
              <tr key={`${s.endpointId}-${s.recordedAtUtc}-${i}`}>
                <td>{new Date(s.recordedAtUtc).toISOString().slice(11, 23)}</td>
                <td><code>{s.endpointCode}</code> {s.endpointName}</td>
                <td><span className={`pill pill-${s.protocol.toLowerCase()}`}>{s.protocol}</span></td>
                <td>
                  {s.isSuccess ? (
                    <span className="pill pill-healthy">OK {s.statusCode ?? "SYN-ACK"}</span>
                  ) : (
                    <span className="pill pill-down">{s.errorCategory} {s.statusCode ?? ""}</span>
                  )}
                </td>
                <td>{formatLatency(s.dnsLookupMs)}</td>
                <td>{formatLatency(s.tcpConnectMs)}</td>
                <td>{s.protocol === "Tcp" ? "—" : formatLatency(s.ttfbMs)}</td>
                <td><strong>{formatLatency(s.totalLatencyMs)}</strong></td>
                <td className="muted">{s.workerNode}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
