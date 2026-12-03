import { useState } from "react";
import type { IncidentDto } from "../../types/telemetry";
import { formatLatency } from "../../utils/telemetryFormatters";

interface Props {
  incidents: IncidentDto[];
  onAcknowledge: (id: string, operator: string) => Promise<void>;
  onResolve: (id: string, note: string) => Promise<void>;
}

export function IncidentsView({ incidents, onAcknowledge, onResolve }: Props) {
  const [statusFilter, setStatusFilter] = useState("");
  const [operator, setOperator] = useState("SRE On-Call");

  const filtered = incidents.filter((inc) => !statusFilter || inc.status === statusFilter);

  return (
    <div className="stack">
      <div className="section-header">
        <div>
          <h1>Incident Response &amp; SLA Audit Log</h1>
          <p className="muted">Automatically opened on consecutive socket/HTTP failures or SLA latency breaches.</p>
        </div>
        <div className="toolbar" style={{ margin: 0 }}>
          <input
            className="input"
            style={{ width: 170 }}
            value={operator}
            onChange={(e) => setOperator(e.target.value)}
            placeholder="Operator name"
          />
          <select className="select" value={statusFilter} onChange={(e) => setStatusFilter(e.target.value)}>
            <option value="">All Statuses</option>
            <option value="Open">Open</option>
            <option value="Acknowledged">Acknowledged</option>
            <option value="Resolved">Resolved</option>
          </select>
          <a
            className="btn btn-sm btn-ghost"
            style={{ textDecoration: "none" }}
            href={`/api/v1/incidents/export/csv${statusFilter ? `?status=${encodeURIComponent(statusFilter)}` : ""}`}
            download
          >
            Export CSV
          </a>
        </div>
      </div>

      <div className="panel table-wrap">
        {filtered.length === 0 ? (
          <div className="muted">No incidents matched this filter.</div>
        ) : (
          <table className="data-table">
            <thead>
              <tr>
                <th>Severity</th>
                <th>Status</th>
                <th>Endpoint</th>
                <th>Incident &amp; Root Cause</th>
                <th>Peak</th>
                <th>Opened (UTC)</th>
                <th>Actions</th>
              </tr>
            </thead>
            <tbody>
              {filtered.map((inc) => (
                <tr key={inc.id}>
                  <td><span className={`pill pill-${inc.severity.toLowerCase()}`}>{inc.severity}</span></td>
                  <td><span className={`pill pill-${inc.status.toLowerCase()}`}>{inc.status}</span></td>
                  <td>
                    <code>{inc.endpointCode}</code>
                    <div className="muted small">{inc.endpointName}</div>
                  </td>
                  <td>
                    <strong>{inc.title}</strong>
                    <div className="muted small">{inc.rootCauseSummary}</div>
                  </td>
                  <td>{formatLatency(inc.peakLatencyMs)}</td>
                  <td>{new Date(inc.openedAtUtc).toLocaleString()}</td>
                  <td>
                    <div className="btn-group">
                      {inc.status === "Open" && (
                        <button className="btn btn-sm btn-ghost" onClick={() => onAcknowledge(inc.id, operator)}>
                          Ack
                        </button>
                      )}
                      {inc.status !== "Resolved" && (
                        <button
                          className="btn btn-sm btn-primary"
                          onClick={() => onResolve(inc.id, `Resolved manually by ${operator}`)}
                        >
                          Resolve
                        </button>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  );
}
