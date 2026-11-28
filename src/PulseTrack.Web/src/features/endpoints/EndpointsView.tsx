import { useState } from "react";
import type { CreateEndpointRequest, MonitoredEndpointDto, ProbeProtocol } from "../../types/telemetry";
import { formatLatency } from "../../utils/telemetryFormatters";

interface Props {
  endpoints: MonitoredEndpointDto[];
  probingId: string | null;
  onCreate: (req: CreateEndpointRequest) => Promise<void>;
  onToggle: (ep: MonitoredEndpointDto) => Promise<void>;
  onDelete: (id: string) => Promise<void>;
  onProbeNow: (id: string) => Promise<void>;
}

export function EndpointsView({ endpoints, probingId, onCreate, onToggle, onDelete, onProbeNow }: Props) {
  const [search, setSearch] = useState("");
  const [protocolFilter, setProtocolFilter] = useState("");
  const [showModal, setShowModal] = useState(false);

  const [code, setCode] = useState("API-NEW-01");
  const [name, setName] = useState("Orders Microservice Health");
  const [protocol, setProtocol] = useState<ProbeProtocol>("Http");
  const [target, setTarget] = useState("http://localhost:5150/api/v1/diagnostics/ping?service=orders");
  const [port, setPort] = useState(1433);
  const [expectedStatus, setExpectedStatus] = useState(200);
  const [timeoutMs, setTimeoutMs] = useState(3500);
  const [intervalSeconds, setIntervalSeconds] = useState(15);
  const [degradedThresholdMs, setDegradedThresholdMs] = useState(300);
  const [envTag, setEnvTag] = useState("Production");
  const [regionTag, setRegionTag] = useState("us-west-2");

  const filtered = endpoints.filter((ep) => {
    if (protocolFilter && ep.protocol !== protocolFilter) return false;
    if (search.trim()) {
      const q = search.trim().toLowerCase();
      return `${ep.code} ${ep.name} ${ep.target} ${ep.environmentTag}`.toLowerCase().includes(q);
    }
    return true;
  });

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    await onCreate({
      code,
      name,
      protocol,
      target,
      port: protocol === "Tcp" ? Number(port) : null,
      expectedStatusCode: protocol === "Tcp" ? null : Number(expectedStatus),
      timeoutMs: Number(timeoutMs),
      intervalSeconds: Number(intervalSeconds),
      degradedThresholdMs: Number(degradedThresholdMs),
      consecutiveFailureThreshold: 3,
      environmentTag: envTag,
      regionTag
    });
    setShowModal(false);
  }

  return (
    <div className="stack">
      <div className="section-header">
        <div>
          <h1>Monitored Endpoints (HTTP / HTTPS / TCP Sockets)</h1>
          <p className="muted">Configure active health checks, SLA degradation thresholds, and failure triggers.</p>
        </div>
        <button className="btn btn-primary" onClick={() => setShowModal(true)}>+ Register Target</button>
      </div>

      <div className="panel toolbar">
        <input
          className="input"
          placeholder="Search code, service, host/URL..."
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
        <select className="select" value={protocolFilter} onChange={(e) => setProtocolFilter(e.target.value)}>
          <option value="">All Protocols</option>
          <option value="Http">HTTP</option>
          <option value="Https">HTTPS</option>
          <option value="Tcp">TCP Socket</option>
        </select>
      </div>

      <div className="panel table-wrap">
        <table className="data-table">
          <thead>
            <tr>
              <th>Code</th>
              <th>Service &amp; Endpoint</th>
              <th>Protocol</th>
              <th>Interval / SLA</th>
              <th>State</th>
              <th>Last Latency</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            {filtered.map((ep) => (
              <tr key={ep.id}>
                <td><code>{ep.code}</code></td>
                <td>
                  <strong>{ep.name}</strong>
                  <div className="muted small">
                    {ep.protocol === "Tcp" ? `${ep.target}:${ep.port}` : ep.target} &bull; {ep.regionTag}
                  </div>
                </td>
                <td><span className={`pill pill-${ep.protocol.toLowerCase()}`}>{ep.protocol}</span></td>
                <td>{ep.intervalSeconds}s / &lt;{ep.degradedThresholdMs} ms</td>
                <td>
                  <span className={`pill pill-${ep.currentHealthState.toLowerCase()}`}>{ep.currentHealthState}</span>
                  {!ep.isEnabled && <span className="pill pill-muted" style={{ marginLeft: 6 }}>Paused</span>}
                </td>
                <td>{formatLatency(ep.lastLatencyMs)}</td>
                <td>
                  <div className="btn-group">
                    <button className="btn btn-sm btn-primary" disabled={probingId === ep.id} onClick={() => onProbeNow(ep.id)}>
                      {probingId === ep.id ? "..." : "Probe"}
                    </button>
                    <button className="btn btn-sm btn-ghost" onClick={() => onToggle(ep)}>
                      {ep.isEnabled ? "Pause" : "Resume"}
                    </button>
                    <button className="btn btn-sm btn-danger" onClick={() => onDelete(ep.id)}>Delete</button>
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {showModal && (
        <div className="modal-backdrop">
          <form className="modal-panel" onSubmit={handleSubmit}>
            <div className="section-header" style={{ marginBottom: 14 }}>
              <h2 style={{ margin: 0 }}>Register Monitored Target</h2>
              <button type="button" className="btn btn-sm btn-ghost" onClick={() => setShowModal(false)}>Close</button>
            </div>

            <div className="form-grid">
              <label className="field">
                <span>Code</span>
                <input className="input" value={code} onChange={(e) => setCode(e.target.value)} required />
              </label>
              <label className="field">
                <span>Protocol</span>
                <select
                  className="select"
                  value={protocol}
                  onChange={(e) => {
                    const next = e.target.value as ProbeProtocol;
                    setProtocol(next);
                    if (next === "Tcp") setTarget("127.0.0.1");
                  }}
                >
                  <option value="Http">HTTP</option>
                  <option value="Https">HTTPS</option>
                  <option value="Tcp">TCP Socket</option>
                </select>
              </label>
            </div>

            <label className="field">
              <span>Service Name</span>
              <input className="input" value={name} onChange={(e) => setName(e.target.value)} required />
            </label>

            <div className="form-grid">
              <label className="field">
                <span>{protocol === "Tcp" ? "Host / IP Address" : "Absolute Target URL"}</span>
                <input className="input" value={target} onChange={(e) => setTarget(e.target.value)} required />
              </label>
              {protocol === "Tcp" ? (
                <label className="field">
                  <span>TCP Port</span>
                  <input className="input" type="number" value={port} onChange={(e) => setPort(Number(e.target.value))} required />
                </label>
              ) : (
                <label className="field">
                  <span>Expected HTTP Status</span>
                  <input className="input" type="number" value={expectedStatus} onChange={(e) => setExpectedStatus(Number(e.target.value))} />
                </label>
              )}
            </div>

            <div className="form-grid">
              <label className="field">
                <span>Timeout (ms)</span>
                <input className="input" type="number" value={timeoutMs} onChange={(e) => setTimeoutMs(Number(e.target.value))} />
              </label>
              <label className="field">
                <span>Interval (sec)</span>
                <input className="input" type="number" value={intervalSeconds} onChange={(e) => setIntervalSeconds(Number(e.target.value))} />
              </label>
              <label className="field">
                <span>SLA Threshold (ms)</span>
                <input className="input" type="number" value={degradedThresholdMs} onChange={(e) => setDegradedThresholdMs(Number(e.target.value))} />
              </label>
              <label className="field">
                <span>Environment / Region</span>
                <div style={{ display: "flex", gap: 6 }}>
                  <input className="input" value={envTag} onChange={(e) => setEnvTag(e.target.value)} />
                  <input className="input" value={regionTag} onChange={(e) => setRegionTag(e.target.value)} />
                </div>
              </label>
            </div>

            <div style={{ display: "flex", justifyContent: "flex-end", gap: 10, marginTop: 14 }}>
              <button type="button" className="btn btn-ghost" onClick={() => setShowModal(false)}>Cancel</button>
              <button type="submit" className="btn btn-primary">Create Endpoint</button>
            </div>
          </form>
        </div>
      )}
    </div>
  );
}
