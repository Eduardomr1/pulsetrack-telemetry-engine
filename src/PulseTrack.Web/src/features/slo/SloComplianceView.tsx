import { useMemo, useState } from "react";
import type {
  CreateMaintenanceWindowRequest,
  MaintenanceWindowDto,
  MonitoredEndpointDto,
  SloComplianceStatusDto,
  UpsertSloPolicyRequest
} from "../../types/telemetry";
import {
  classifyBurnSeverity,
  computeBudgetBarTone,
  formatBurnRate,
  formatErrorBudgetMinutes,
  partitionMaintenanceWindows,
  summarizeSloCompliance
} from "../../utils/sloHelpers";
import { formatLatency } from "../../utils/telemetryFormatters";

interface Props {
  statuses: SloComplianceStatusDto[];
  endpoints: MonitoredEndpointDto[];
  maintenanceWindows: MaintenanceWindowDto[];
  savingPolicy: boolean;
  savingMaintenance: boolean;
  cancellingWindowId: string | null;
  onUpsertPolicy: (endpointId: string, request: UpsertSloPolicyRequest) => Promise<void>;
  onCreateMaintenance: (request: CreateMaintenanceWindowRequest) => Promise<void>;
  onCancelMaintenance: (id: string) => Promise<void>;
  onRefresh: () => Promise<void>;
}

function toLocalDateTimeInput(date: Date): string {
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

export function SloComplianceView({
  statuses,
  endpoints,
  maintenanceWindows,
  savingPolicy,
  savingMaintenance,
  cancellingWindowId,
  onUpsertPolicy,
  onCreateMaintenance,
  onCancelMaintenance,
  onRefresh
}: Props) {
  const [showPolicyModal, setShowPolicyModal] = useState(false);
  const [showMaintenanceModal, setShowMaintenanceModal] = useState(false);
  const [showHistoricalMaintenance, setShowHistoricalMaintenance] = useState(false);

  // SLO Policy Editor Form State
  const [selectedEndpointId, setSelectedEndpointId] = useState<string>("");
  const [policyName, setPolicyName] = useState("Tier-1 Availability & Latency SLO");
  const [targetAvailabilityPct, setTargetAvailabilityPct] = useState(99.9);
  const [targetP95LatencyMs, setTargetP95LatencyMs] = useState(250);
  const [windowDays, setWindowDays] = useState(30);
  const [slowBurnThreshold, setSlowBurnThreshold] = useState(2.0);
  const [fastBurnThreshold, setFastBurnThreshold] = useState(6.0);
  const [policyEnabled, setPolicyEnabled] = useState(true);

  // Maintenance Window Form State
  const [maintEndpointId, setMaintEndpointId] = useState<string>("GLOBAL");
  const [maintTitle, setMaintTitle] = useState("Planned Rolling Deployment");
  const [maintReason, setMaintReason] = useState("Database schema upgrade and blue/green node rotation.");
  const [maintCreatedBy, setMaintCreatedBy] = useState("On-Call SRE");
  const [maintStartLocal, setMaintStartLocal] = useState(() => toLocalDateTimeInput(new Date()));
  const [maintEndLocal, setMaintEndLocal] = useState(() => toLocalDateTimeInput(new Date(Date.now() + 60 * 60 * 1000)));

  const summary = useMemo(() => summarizeSloCompliance(statuses), [statuses]);
  const partitioned = useMemo(() => partitionMaintenanceWindows(maintenanceWindows), [maintenanceWindows]);

  const displayedMaintenance = useMemo(
    () => (showHistoricalMaintenance
      ? [...partitioned.active, ...partitioned.scheduled, ...partitioned.historical]
      : [...partitioned.active, ...partitioned.scheduled]),
    [partitioned, showHistoricalMaintenance]
  );

  function openNewPolicyModal() {
    const existingIds = new Set(statuses.map((s) => s.endpointId));
    const preferred = endpoints.find((e) => !existingIds.has(e.id)) ?? endpoints[0];
    if (preferred) {
      const existing = statuses.find((s) => s.endpointId === preferred.id);
      if (existing) {
        openEditPolicyModal(existing);
        return;
      }
      setSelectedEndpointId(preferred.id);
      setPolicyName(`${preferred.name} 30d SLO`);
      setTargetAvailabilityPct(99.9);
      setTargetP95LatencyMs(preferred.degradedThresholdMs);
      setWindowDays(30);
      setSlowBurnThreshold(2.0);
      setFastBurnThreshold(6.0);
      setPolicyEnabled(true);
    }
    setShowPolicyModal(true);
  }

  function openEditPolicyModal(status: SloComplianceStatusDto) {
    setSelectedEndpointId(status.endpointId);
    setPolicyName(status.policyName);
    setTargetAvailabilityPct(status.targetAvailabilityPct);
    setTargetP95LatencyMs(status.targetP95LatencyMs);
    setWindowDays(status.windowDays);
    setSlowBurnThreshold(status.slowBurnThreshold);
    setFastBurnThreshold(status.fastBurnThreshold);
    setPolicyEnabled(status.isEnabled);
    setShowPolicyModal(true);
  }

  function applyMaintenancePreset(minutes: number) {
    const now = new Date();
    setMaintStartLocal(toLocalDateTimeInput(now));
    setMaintEndLocal(toLocalDateTimeInput(new Date(now.getTime() + minutes * 60 * 1000)));
  }

  async function handleSavePolicy(e: React.FormEvent) {
    e.preventDefault();
    if (!selectedEndpointId) {
      return;
    }

    await onUpsertPolicy(selectedEndpointId, {
      name: policyName,
      targetAvailabilityPct: Number(targetAvailabilityPct),
      targetP95LatencyMs: Number(targetP95LatencyMs),
      windowDays: Number(windowDays),
      fastBurnThreshold: Number(fastBurnThreshold),
      slowBurnThreshold: Number(slowBurnThreshold),
      isEnabled: policyEnabled
    });
    setShowPolicyModal(false);
  }

  async function handleCreateMaintenance(e: React.FormEvent) {
    e.preventDefault();
    const startsIso = new Date(maintStartLocal).toISOString();
    const endsIso = new Date(maintEndLocal).toISOString();

    await onCreateMaintenance({
      endpointId: maintEndpointId === "GLOBAL" ? null : maintEndpointId,
      title: maintTitle,
      reason: maintReason,
      startsAtUtc: startsIso,
      endsAtUtc: endsIso,
      createdBy: maintCreatedBy
    });
    setShowMaintenanceModal(false);
  }

  return (
    <div className="stack">
      <div className="section-header">
        <div>
          <h1>SLO Error-Budget Burn Rate &amp; Maintenance Windows</h1>
          <p className="muted">
            Track rolling 7d/30d availability error budgets, multi-threshold burn rates, P95 latency objectives, and alert-silencing maintenance schedules.
          </p>
        </div>
        <div className="btn-group">
          <button className="btn btn-ghost" onClick={() => void onRefresh()}>
            Recalculate SLOs
          </button>
          <button
            className="btn btn-ghost"
            onClick={() => {
              applyMaintenancePreset(60);
              setShowMaintenanceModal(true);
            }}
          >
            + Schedule Maintenance
          </button>
          <button
            className="btn btn-primary"
            disabled={endpoints.length === 0}
            onClick={openNewPolicyModal}
          >
            + Configure SLO Policy
          </button>
        </div>
      </div>

      {partitioned.active.length > 0 && (
        <div className="maintenance-banner" role="status">
          <div>
            <strong>
              {partitioned.active.length} Active Maintenance Silence{partitioned.active.length > 1 ? "s" : ""} in Effect
            </strong>
            <span className="muted" style={{ marginLeft: 10 }}>
              Incident opening and webhook alert dispatches are suppressed for covered targets while telemetry samples continue recording.
            </span>
          </div>
          <span className="pill pill-maintenance">SILENCING ACTIVE</span>
        </div>
      )}

      <div className="kpi-grid">
        <div className="panel">
          <div className="kpi-label">SLO Compliance Rate</div>
          <div className={`kpi-value ${summary.breachedCount > 0 ? "text-rose" : summary.burningCount > 0 ? "text-amber" : "text-emerald"}`}>
            {summary.complianceRatePct.toFixed(1)}%
          </div>
          <div className="kpi-sub">
            {summary.compliantCount} compliant &bull; {summary.burningCount} burning &bull; {summary.breachedCount} breached
          </div>
        </div>
        <div className="panel">
          <div className="kpi-label">Avg Error Budget Remaining</div>
          <div className={`kpi-value ${summary.avgErrorBudgetRemainingPct >= 50 ? "text-emerald" : summary.avgErrorBudgetRemainingPct > 0 ? "text-amber" : "text-rose"}`}>
            {summary.avgErrorBudgetRemainingPct.toFixed(1)}%
          </div>
          <div className="kpi-sub">Across {summary.totalPolicies} active SLO policies</div>
        </div>
        <div className="panel">
          <div className="kpi-label">Peak Burn Rate</div>
          <div className={`kpi-value ${summary.peakBurnRate >= 6 ? "text-rose" : summary.peakBurnRate >= 2 ? "text-amber" : "text-emerald"}`}>
            {formatBurnRate(summary.peakBurnRate)}
          </div>
          <div className="kpi-sub">Slow &ge; 2.0x &bull; Fast &ge; 6.0x</div>
        </div>
        <div className="panel">
          <div className="kpi-label">Maintenance Silences</div>
          <div className="kpi-value">{partitioned.active.length}</div>
          <div className="kpi-sub">
            {partitioned.scheduled.length} upcoming &bull; {summary.inMaintenanceCount} endpoints silenced
          </div>
        </div>
      </div>

      <div className="panel table-wrap">
        <h2 className="panel-title">Endpoint SLO Error Budgets &amp; Burn Rates</h2>
        {statuses.length === 0 ? (
          <div className="muted">
            No SLO policies configured yet. Click &ldquo;+ Configure SLO Policy&rdquo; to attach an error-budget objective to an endpoint.
          </div>
        ) : (
          <table className="data-table">
            <thead>
              <tr>
                <th>Endpoint &amp; Policy</th>
                <th>Window</th>
                <th>Availability (Obs / Target)</th>
                <th>P95 Latency (Obs / Target)</th>
                <th>Error Budget Remaining</th>
                <th>Burn Rate</th>
                <th>Compliance</th>
                <th>Actions</th>
              </tr>
            </thead>
            <tbody>
              {statuses.map((slo) => {
                const burnSeverity = classifyBurnSeverity(
                  slo.burnRate,
                  slo.slowBurnThreshold,
                  slo.fastBurnThreshold
                );
                const barTone = computeBudgetBarTone(slo.errorBudgetRemainingPct, slo.complianceState);

                return (
                  <tr key={slo.policyId}>
                    <td>
                      <div style={{ display: "flex", alignItems: "center", gap: 6, flexWrap: "wrap" }}>
                        <strong>{slo.endpointCode}</strong>
                        {slo.isInMaintenance && (
                          <span className="pill pill-maintenance">Maintenance</span>
                        )}
                        {!slo.isEnabled && (
                          <span className="pill pill-muted">Disabled</span>
                        )}
                      </div>
                      <div className="muted small">{slo.policyName}</div>
                    </td>
                    <td>
                      <span className="pill pill-http">{slo.windowDays}d</span>
                      <div className="muted small">{slo.totalSamples} probes</div>
                    </td>
                    <td>
                      <strong className={slo.availabilitySloMet ? "text-emerald" : "text-rose"}>
                        {slo.observedAvailabilityPct.toFixed(3)}%
                      </strong>
                      <div className="muted small">
                        Target {slo.targetAvailabilityPct.toFixed(2)}% ({slo.failedSamples} err)
                      </div>
                    </td>
                    <td>
                      <strong className={slo.latencySloMet ? "text-emerald" : "text-amber"}>
                        {formatLatency(slo.observedP95LatencyMs)}
                      </strong>
                      <div className="muted small">Target &le; {slo.targetP95LatencyMs} ms</div>
                    </td>
                    <td style={{ minWidth: 190 }}>
                      <div style={{ display: "flex", justifyContent: "space-between", fontSize: 12, marginBottom: 4 }}>
                        <strong>{slo.errorBudgetRemainingPct.toFixed(1)}%</strong>
                        <span className="muted">
                          {formatErrorBudgetMinutes(slo.errorBudgetConsumedMinutes)} / {formatErrorBudgetMinutes(slo.errorBudgetMinutes)}
                        </span>
                      </div>
                      <div className="budget-bar-track" role="progressbar" aria-valuenow={slo.errorBudgetRemainingPct} aria-valuemin={0} aria-valuemax={100}>
                        <div
                          className={`budget-bar-fill budget-${barTone}`}
                          style={{ width: `${Math.max(2, Math.min(100, slo.errorBudgetRemainingPct))}%` }}
                        />
                      </div>
                    </td>
                    <td>
                      <span className={`pill burn-${burnSeverity}`}>
                        {formatBurnRate(slo.burnRate)}
                      </span>
                      <div className="muted small">
                        {burnSeverity === "fast-burn"
                          ? `Fast (>=${slo.fastBurnThreshold}x)`
                          : burnSeverity === "slow-burn"
                            ? `Slow (>=${slo.slowBurnThreshold}x)`
                            : "Nominal"}
                      </div>
                    </td>
                    <td>
                      <span className={`pill pill-${slo.complianceState.toLowerCase()}`}>
                        {slo.complianceState}
                      </span>
                    </td>
                    <td>
                      <button className="btn btn-sm btn-ghost" onClick={() => openEditPolicyModal(slo)}>
                        Edit Policy
                      </button>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
      </div>

      <div className="panel stack">
        <div className="section-header" style={{ alignItems: "center" }}>
          <div>
            <h2 className="panel-title" style={{ margin: 0 }}>Active &amp; Scheduled Maintenance Windows</h2>
            <div className="muted small">
              Global or endpoint-scoped alert silencing windows. Telemetry probes continue persisting while incidents and alert webhooks stay muted.
            </div>
          </div>
          <div className="toolbar">
            <label className="checkbox-label">
              <input
                type="checkbox"
                checked={showHistoricalMaintenance}
                onChange={(e) => setShowHistoricalMaintenance(e.target.checked)}
              />
              Show Completed &amp; Cancelled ({partitioned.historical.length})
            </label>
          </div>
        </div>

        <div className="table-wrap">
          {displayedMaintenance.length === 0 ? (
            <div className="muted">
              No active or scheduled maintenance windows. Click &ldquo;+ Schedule Maintenance&rdquo; to silence an upcoming rollout or failover drill.
            </div>
          ) : (
            <table className="data-table">
              <thead>
                <tr>
                  <th>Scope</th>
                  <th>Window &amp; Reason</th>
                  <th>Schedule (Local)</th>
                  <th>Owner</th>
                  <th>Status</th>
                  <th>Actions</th>
                </tr>
              </thead>
              <tbody>
                {displayedMaintenance.map((win) => (
                  <tr key={win.id}>
                    <td>
                      {win.isGlobal ? (
                        <span className="pill pill-tcp">GLOBAL</span>
                      ) : (
                        <>
                          <strong>{win.endpointCode ?? "Endpoint"}</strong>
                          <div className="muted small">{win.endpointName}</div>
                        </>
                      )}
                    </td>
                    <td>
                      <strong>{win.title}</strong>
                      <div className="muted small">{win.reason}</div>
                    </td>
                    <td className="small">
                      <div>{new Date(win.startsAtUtc).toLocaleString()}</div>
                      <div className="muted">&rarr; {new Date(win.endsAtUtc).toLocaleString()}</div>
                    </td>
                    <td className="small">{win.createdBy}</td>
                    <td>
                      <span className={`pill pill-maint-${win.status.toLowerCase()}`}>
                        {win.status}
                      </span>
                    </td>
                    <td>
                      {!win.isCancelled && (win.status === "Active" || win.status === "Scheduled") ? (
                        <button
                          className="btn btn-sm btn-danger"
                          disabled={cancellingWindowId === win.id}
                          onClick={() => void onCancelMaintenance(win.id)}
                        >
                          {cancellingWindowId === win.id ? "Cancelling..." : "Cancel Window"}
                        </button>
                      ) : (
                        <span className="muted small">&mdash;</span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      </div>

      {showPolicyModal && (
        <div className="modal-backdrop">
          <form className="modal-panel" onSubmit={handleSavePolicy}>
            <div className="section-header" style={{ marginBottom: 14 }}>
              <h2 style={{ margin: 0 }}>Configure SLO Error-Budget Policy</h2>
              <button type="button" className="btn btn-sm btn-ghost" onClick={() => setShowPolicyModal(false)}>
                Close
              </button>
            </div>

            <div className="form-grid">
              <label className="field">
                <span>Target Endpoint</span>
                <select
                  className="select"
                  value={selectedEndpointId}
                  onChange={(e) => setSelectedEndpointId(e.target.value)}
                  required
                >
                  {endpoints.map((ep) => (
                    <option key={ep.id} value={ep.id}>
                      {ep.code} — {ep.name}
                    </option>
                  ))}
                </select>
              </label>

              <label className="field">
                <span>Policy Name</span>
                <input
                  className="input"
                  value={policyName}
                  onChange={(e) => setPolicyName(e.target.value)}
                  minLength={3}
                  maxLength={140}
                  required
                />
              </label>
            </div>

            <div className="form-grid">
              <label className="field">
                <span>Target Availability % (90.001 – 99.999)</span>
                <input
                  className="input"
                  type="number"
                  step="0.001"
                  min={90.001}
                  max={99.999}
                  value={targetAvailabilityPct}
                  onChange={(e) => setTargetAvailabilityPct(Number(e.target.value))}
                  required
                />
              </label>

              <label className="field">
                <span>Target P95 Latency (ms)</span>
                <input
                  className="input"
                  type="number"
                  min={10}
                  max={60000}
                  value={targetP95LatencyMs}
                  onChange={(e) => setTargetP95LatencyMs(Number(e.target.value))}
                  required
                />
              </label>
            </div>

            <div className="form-grid">
              <label className="field">
                <span>Rolling Window (Days)</span>
                <select
                  className="select"
                  value={windowDays}
                  onChange={(e) => setWindowDays(Number(e.target.value))}
                >
                  <option value={7}>7 Days (Fast Feedback)</option>
                  <option value={14}>14 Days (Sprint Window)</option>
                  <option value={30}>30 Days (Monthly SRE Standard)</option>
                  <option value={90}>90 Days (Quarterly SLA)</option>
                </select>
              </label>

              <label className="field">
                <span>Policy Status</span>
                <div className="checkbox-label" style={{ paddingTop: 8 }}>
                  <input
                    type="checkbox"
                    checked={policyEnabled}
                    onChange={(e) => setPolicyEnabled(e.target.checked)}
                  />
                  <span>Policy Enabled</span>
                </div>
              </label>
            </div>

            <div className="form-grid">
              <label className="field">
                <span>Slow Burn Threshold (x)</span>
                <input
                  className="input"
                  type="number"
                  step="0.1"
                  min={0.1}
                  max={100}
                  value={slowBurnThreshold}
                  onChange={(e) => setSlowBurnThreshold(Number(e.target.value))}
                  required
                />
              </label>

              <label className="field">
                <span>Fast Burn Threshold (x)</span>
                <input
                  className="input"
                  type="number"
                  step="0.1"
                  min={0.2}
                  max={1000}
                  value={fastBurnThreshold}
                  onChange={(e) => setFastBurnThreshold(Number(e.target.value))}
                  required
                />
              </label>
            </div>

            <div style={{ display: "flex", justifyContent: "flex-end", gap: 10, marginTop: 14 }}>
              <button type="button" className="btn btn-ghost" onClick={() => setShowPolicyModal(false)}>
                Cancel
              </button>
              <button type="submit" className="btn btn-primary" disabled={savingPolicy}>
                {savingPolicy ? "Saving..." : "Save SLO Policy"}
              </button>
            </div>
          </form>
        </div>
      )}

      {showMaintenanceModal && (
        <div className="modal-backdrop">
          <form className="modal-panel" onSubmit={handleCreateMaintenance}>
            <div className="section-header" style={{ marginBottom: 14 }}>
              <h2 style={{ margin: 0 }}>Schedule Maintenance Window</h2>
              <button type="button" className="btn btn-sm btn-ghost" onClick={() => setShowMaintenanceModal(false)}>
                Close
              </button>
            </div>

            <div className="form-grid">
              <label className="field">
                <span>Silence Scope</span>
                <select
                  className="select"
                  value={maintEndpointId}
                  onChange={(e) => setMaintEndpointId(e.target.value)}
                >
                  <option value="GLOBAL">Global (All Monitored Endpoints)</option>
                  {endpoints.map((ep) => (
                    <option key={ep.id} value={ep.id}>
                      {ep.code} — {ep.name}
                    </option>
                  ))}
                </select>
              </label>

              <label className="field">
                <span>Scheduled By (Owner)</span>
                <input
                  className="input"
                  value={maintCreatedBy}
                  onChange={(e) => setMaintCreatedBy(e.target.value)}
                  minLength={2}
                  maxLength={120}
                  required
                />
              </label>
            </div>

            <label className="field">
              <span>Window Title</span>
              <input
                className="input"
                value={maintTitle}
                onChange={(e) => setMaintTitle(e.target.value)}
                minLength={3}
                maxLength={160}
                required
              />
            </label>

            <label className="field">
              <span>Operational Reason</span>
              <input
                className="input"
                value={maintReason}
                onChange={(e) => setMaintReason(e.target.value)}
                minLength={3}
                maxLength={500}
                required
              />
            </label>

            <div style={{ display: "flex", alignItems: "center", gap: 8, marginBottom: 12 }}>
              <span className="muted small">Quick Duration:</span>
              {[15, 30, 60, 120].map((mins) => (
                <button
                  key={mins}
                  type="button"
                  className="btn btn-sm btn-ghost"
                  onClick={() => applyMaintenancePreset(mins)}
                >
                  {mins >= 60 ? `${mins / 60}h` : `${mins}m`}
                </button>
              ))}
            </div>

            <div className="form-grid">
              <label className="field">
                <span>Starts At (Local &rarr; Stored UTC)</span>
                <input
                  className="input"
                  type="datetime-local"
                  value={maintStartLocal}
                  onChange={(e) => setMaintStartLocal(e.target.value)}
                  required
                />
              </label>

              <label className="field">
                <span>Ends At (Local &rarr; Stored UTC)</span>
                <input
                  className="input"
                  type="datetime-local"
                  value={maintEndLocal}
                  onChange={(e) => setMaintEndLocal(e.target.value)}
                  required
                />
              </label>
            </div>

            <div style={{ display: "flex", justifyContent: "flex-end", gap: 10, marginTop: 14 }}>
              <button type="button" className="btn btn-ghost" onClick={() => setShowMaintenanceModal(false)}>
                Cancel
              </button>
              <button type="submit" className="btn btn-primary" disabled={savingMaintenance}>
                {savingMaintenance ? "Scheduling..." : "Schedule Silence"}
              </button>
            </div>
          </form>
        </div>
      )}
    </div>
  );
}
