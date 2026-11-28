import { useMemo, useState } from "react";
import type {
  AlertChannelDto,
  AlertChannelType,
  AlertDispatchLogDto,
  CreateAlertChannelRequest,
  IncidentSeverity
} from "../../types/telemetry";
import {
  buildSimulatorTargetUrl,
  filterDispatchLogs,
  formatPrettyJson,
  formatSignatureShort,
  summarizeDispatchStats
} from "../../utils/alertHelpers";
import { formatLatency } from "../../utils/telemetryFormatters";

interface Props {
  channels: AlertChannelDto[];
  dispatches: AlertDispatchLogDto[];
  testingChannelId: string | null;
  onCreateChannel: (req: CreateAlertChannelRequest) => Promise<void>;
  onToggleChannel: (channel: AlertChannelDto) => Promise<void>;
  onDeleteChannel: (id: string) => Promise<void>;
  onSendTestAlert: (id: string) => Promise<void>;
  onRefreshDispatches: () => Promise<void>;
}

export function AlertsView({
  channels,
  dispatches,
  testingChannelId,
  onCreateChannel,
  onToggleChannel,
  onDeleteChannel,
  onSendTestAlert,
  onRefreshDispatches
}: Props) {
  const [showCreateModal, setShowCreateModal] = useState(false);
  const [inspectLog, setInspectLog] = useState<AlertDispatchLogDto | null>(null);

  const [name, setName] = useState("Discord Incident War-Room");
  const [channelType, setChannelType] = useState<AlertChannelType>("Discord");
  const [targetUrl, setTargetUrl] = useState(buildSimulatorTargetUrl("Discord"));
  const [signingSecret, setSigningSecret] = useState("pt_sim_discord_secret_2026");
  const [minSeverity, setMinSeverity] = useState<IncidentSeverity>("Warning");
  const [cooldownMinutes, setCooldownMinutes] = useState(5);

  const [eventFilter, setEventFilter] = useState("");
  const [outcomeFilter, setOutcomeFilter] = useState<"all" | "succeeded" | "failed">("all");
  const [search, setSearch] = useState("");

  const stats = useMemo(() => summarizeDispatchStats(dispatches), [dispatches]);
  const activeChannelCount = useMemo(() => channels.filter((c) => c.isEnabled).length, [channels]);
  const filteredDispatches = useMemo(
    () => filterDispatchLogs(dispatches, eventFilter, outcomeFilter, search),
    [dispatches, eventFilter, outcomeFilter, search]
  );

  function handleChannelTypeChange(nextType: AlertChannelType) {
    setChannelType(nextType);
    setTargetUrl(buildSimulatorTargetUrl(nextType));
  }

  function generateSecret() {
    const suffix = Math.random().toString(36).slice(2, 10) + Math.random().toString(36).slice(2, 8);
    setSigningSecret(`pt_hmac_${suffix}`);
  }

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    await onCreateChannel({
      name,
      channelType,
      targetUrl,
      signingSecret,
      minSeverity,
      cooldownMinutes: Number(cooldownMinutes),
      isEnabled: true
    });
    setShowCreateModal(false);
  }

  return (
    <div className="stack">
      <div className="section-header">
        <div>
          <h1>Alert Channels &amp; Automated Incident Dispatch</h1>
          <p className="muted">
            HMAC-SHA256 signed notifications for Slack Block Kit, Discord Embeds, and Generic Webhooks with severity &amp; cooldown guards.
          </p>
        </div>
        <div className="btn-group">
          <button className="btn btn-ghost" onClick={() => void onRefreshDispatches()}>
            Refresh Logs
          </button>
          <button className="btn btn-primary" onClick={() => setShowCreateModal(true)}>
            + Register Channel
          </button>
        </div>
      </div>

      <div className="kpi-grid">
        <div className="panel">
          <div className="kpi-label">Active Alert Channels</div>
          <div className="kpi-value text-emerald">{activeChannelCount}</div>
          <div className="kpi-sub">{channels.length} total configured routes</div>
        </div>
        <div className="panel">
          <div className="kpi-label">Recent Dispatches</div>
          <div className="kpi-value">{stats.total}</div>
          <div className="kpi-sub">{stats.succeeded} delivered / {stats.failed} failed</div>
        </div>
        <div className="panel">
          <div className="kpi-label">Delivery Success Rate</div>
          <div className={`kpi-value ${stats.successRatePct >= 95 ? "text-emerald" : "text-rose"}`}>
            {stats.successRatePct.toFixed(1)}%
          </div>
          <div className="kpi-sub">X-PulseTrack-Signature-256 verified</div>
        </div>
        <div className="panel">
          <div className="kpi-label">Avg Webhook Latency</div>
          <div className="kpi-value">{formatLatency(stats.avgLatencyMs)}</div>
          <div className="kpi-sub">End-to-end HTTP POST duration</div>
        </div>
      </div>

      <div className="panel table-wrap">
        <h2 className="panel-title">Configured Notification Channels</h2>
        {channels.length === 0 ? (
          <div className="muted">No alert channels configured yet. Register a Slack, Discord, or Webhook target above.</div>
        ) : (
          <table className="data-table">
            <thead>
              <tr>
                <th>Channel</th>
                <th>Type</th>
                <th>Min Severity</th>
                <th>Cooldown</th>
                <th>Status</th>
                <th>Last Notified</th>
                <th>Actions</th>
              </tr>
            </thead>
            <tbody>
              {channels.map((ch) => (
                <tr key={ch.id}>
                  <td>
                    <strong>{ch.name}</strong>
                    <div className="muted small">
                      <code>{ch.targetUrl}</code> &bull; secret <code>{ch.signingSecretPreview}</code>
                    </div>
                  </td>
                  <td>
                    <span className={`pill pill-${ch.channelType.toLowerCase()}`}>{ch.channelType}</span>
                  </td>
                  <td>
                    <span className={`pill pill-${ch.minSeverity.toLowerCase()}`}>{ch.minSeverity}</span>
                  </td>
                  <td>{ch.cooldownMinutes}m</td>
                  <td>
                    <span className={`pill ${ch.isEnabled ? "pill-healthy" : "pill-muted"}`}>
                      {ch.isEnabled ? "Active" : "Paused"}
                    </span>
                  </td>
                  <td className="small muted">
                    {ch.lastNotifiedAtUtc ? new Date(ch.lastNotifiedAtUtc).toLocaleString() : "Never"}
                  </td>
                  <td>
                    <div className="btn-group">
                      <button
                        className="btn btn-sm btn-primary"
                        disabled={testingChannelId === ch.id}
                        onClick={() => void onSendTestAlert(ch.id)}
                      >
                        {testingChannelId === ch.id ? "Sending..." : "Send Test"}
                      </button>
                      <button className="btn btn-sm btn-ghost" onClick={() => void onToggleChannel(ch)}>
                        {ch.isEnabled ? "Pause" : "Resume"}
                      </button>
                      <button className="btn btn-sm btn-danger" onClick={() => void onDeleteChannel(ch.id)}>
                        Delete
                      </button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      <div className="panel stack">
        <div className="section-header" style={{ alignItems: "center" }}>
          <h2 className="panel-title" style={{ margin: 0 }}>Dispatch Audit Logs (HMAC-SHA256 Verified)</h2>
          <div className="toolbar" style={{ margin: 0 }}>
            <input
              className="input"
              placeholder="Search channel, event, payload..."
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
            <select className="select" value={eventFilter} onChange={(e) => setEventFilter(e.target.value)}>
              <option value="">All Events</option>
              <option value="incident.opened">incident.opened</option>
              <option value="incident.resolved">incident.resolved</option>
              <option value="alert.test">alert.test</option>
            </select>
            <select
              className="select"
              value={outcomeFilter}
              onChange={(e) => setOutcomeFilter(e.target.value as "all" | "succeeded" | "failed")}
            >
              <option value="all">All Outcomes</option>
              <option value="succeeded">Delivered</option>
              <option value="failed">Failed</option>
            </select>
          </div>
        </div>

        <div className="table-wrap">
          {filteredDispatches.length === 0 ? (
            <div className="muted">No dispatch logs recorded yet. Click &ldquo;Send Test&rdquo; on any channel to verify end-to-end HMAC delivery.</div>
          ) : (
            <table className="data-table mono-table">
              <thead>
                <tr>
                  <th>Dispatched (UTC)</th>
                  <th>Channel</th>
                  <th>Event</th>
                  <th>HTTP</th>
                  <th>Outcome</th>
                  <th>Latency</th>
                  <th>HMAC Signature</th>
                  <th>Payload</th>
                </tr>
              </thead>
              <tbody>
                {filteredDispatches.map((log) => (
                  <tr key={log.id}>
                    <td>{new Date(log.dispatchedAtUtc).toLocaleTimeString()}</td>
                    <td>
                      <strong>{log.channelName}</strong>
                      <div className="muted small">{log.channelType}</div>
                    </td>
                    <td>
                      <span className={`pill pill-event-${log.eventType.replace(".", "-")}`}>{log.eventType}</span>
                    </td>
                    <td>{log.httpStatusCode ?? "ERR"}</td>
                    <td>
                      <span className={`pill ${log.succeeded ? "pill-healthy" : "pill-down"}`}>
                        {log.succeeded ? "Delivered" : "Failed"}
                      </span>
                    </td>
                    <td>{formatLatency(log.durationMs)}</td>
                    <td title={log.signatureHeader}>{formatSignatureShort(log.signatureHeader)}</td>
                    <td>
                      <button className="btn btn-sm btn-ghost" onClick={() => setInspectLog(log)}>
                        Inspect JSON
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      </div>

      {showCreateModal && (
        <div className="modal-backdrop">
          <form className="modal-panel" onSubmit={handleSubmit}>
            <div className="section-header" style={{ marginBottom: 14 }}>
              <h2 style={{ margin: 0 }}>Register Alert Notification Channel</h2>
              <button type="button" className="btn btn-sm btn-ghost" onClick={() => setShowCreateModal(false)}>
                Close
              </button>
            </div>

            <div className="form-grid">
              <label className="field">
                <span>Channel Name</span>
                <input className="input" value={name} onChange={(e) => setName(e.target.value)} required />
              </label>
              <label className="field">
                <span>Channel Type</span>
                <select
                  className="select"
                  value={channelType}
                  onChange={(e) => handleChannelTypeChange(e.target.value as AlertChannelType)}
                >
                  <option value="Slack">Slack (Block Kit)</option>
                  <option value="Discord">Discord (Webhook Embed)</option>
                  <option value="GenericWebhook">Generic JSON Webhook</option>
                </select>
              </label>
            </div>

            <label className="field">
              <span>Target Webhook URL (Built-in Simulator Pre-filled)</span>
              <input className="input" value={targetUrl} onChange={(e) => setTargetUrl(e.target.value)} required />
            </label>

            <label className="field">
              <span>HMAC-SHA256 Signing Secret (min 8 chars)</span>
              <div style={{ display: "flex", gap: 8 }}>
                <input
                  className="input"
                  style={{ flex: 1 }}
                  value={signingSecret}
                  onChange={(e) => setSigningSecret(e.target.value)}
                  required
                />
                <button type="button" className="btn btn-ghost" onClick={generateSecret}>
                  Generate
                </button>
              </div>
            </label>

            <div className="form-grid">
              <label className="field">
                <span>Minimum Severity</span>
                <select
                  className="select"
                  value={minSeverity}
                  onChange={(e) => setMinSeverity(e.target.value as IncidentSeverity)}
                >
                  <option value="Warning">Warning &amp; Critical</option>
                  <option value="Critical">Critical Only</option>
                </select>
              </label>
              <label className="field">
                <span>Cooldown Window (minutes)</span>
                <input
                  className="input"
                  type="number"
                  min={0}
                  max={1440}
                  value={cooldownMinutes}
                  onChange={(e) => setCooldownMinutes(Number(e.target.value))}
                  required
                />
              </label>
            </div>

            <div style={{ display: "flex", justifyContent: "flex-end", gap: 10, marginTop: 14 }}>
              <button type="button" className="btn btn-ghost" onClick={() => setShowCreateModal(false)}>
                Cancel
              </button>
              <button type="submit" className="btn btn-primary">
                Save Channel
              </button>
            </div>
          </form>
        </div>
      )}

      {inspectLog && (
        <div className="modal-backdrop">
          <div className="modal-panel">
            <div className="section-header" style={{ marginBottom: 12 }}>
              <div>
                <h2 style={{ margin: 0 }}>Dispatch Payload Inspector</h2>
                <div className="muted small">
                  {inspectLog.channelName} ({inspectLog.channelType}) &bull; {inspectLog.eventType} &bull; HTTP {inspectLog.httpStatusCode ?? "ERR"}
                </div>
              </div>
              <button className="btn btn-sm btn-ghost" onClick={() => setInspectLog(null)}>Close</button>
            </div>
            <div className="field">
              <span>X-PulseTrack-Signature-256</span>
              <code className="signature-box">{inspectLog.signatureHeader}</code>
            </div>
            <div className="field">
              <span>JSON Webhook Body</span>
              <pre className="code-preview">{formatPrettyJson(inspectLog.payloadJson)}</pre>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
