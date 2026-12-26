export type ProbeProtocol = "Http" | "Https" | "Tcp";
export type HealthState = "Unknown" | "Healthy" | "Degraded" | "Down";
export type AlertChannelType = "Slack" | "Discord" | "GenericWebhook";
export type IncidentSeverity = "Warning" | "Critical";
export type SloComplianceState = "Compliant" | "Burning" | "Breached";
export type BurnRateAlertLevel = "None" | "SlowBurn" | "FastBurn";
export type MaintenanceWindowStatus = "Active" | "Scheduled" | "Completed" | "Cancelled";
export type AnomalySeverity = "Normal" | "Warning" | "Critical";

export interface MonitoredEndpointDto {
  id: string;
  code: string;
  name: string;
  protocol: ProbeProtocol;
  target: string;
  port: number | null;
  expectedStatusCode: number | null;
  timeoutMs: number;
  intervalSeconds: number;
  degradedThresholdMs: number;
  consecutiveFailureThreshold: number;
  environmentTag: string;
  regionTag: string;
  isEnabled: boolean;
  currentHealthState: HealthState;
  consecutiveFailures: number;
  lastProbedAtUtc: string | null;
  lastLatencyMs: number | null;
}

export interface CreateEndpointRequest {
  code: string;
  name: string;
  protocol: ProbeProtocol;
  target: string;
  port: number | null;
  expectedStatusCode: number | null;
  timeoutMs: number;
  intervalSeconds: number;
  degradedThresholdMs: number;
  consecutiveFailureThreshold: number;
  environmentTag: string;
  regionTag: string;
}

export interface LiveProbeEventDto {
  endpointId: string;
  endpointCode: string;
  endpointName: string;
  protocol: string;
  recordedAtUtc: string;
  isSuccess: boolean;
  statusCode: number | null;
  dnsLookupMs: number;
  tcpConnectMs: number;
  ttfbMs: number;
  totalLatencyMs: number;
  responseBytes: number;
  errorCategory: string;
  errorMessage: string | null;
  healthState: string;
  workerNode: string;
}

export interface EndpointPercentileMetricsDto {
  endpointId: string;
  code: string;
  name: string;
  protocol: string;
  environmentTag: string;
  currentHealthState: string;
  totalSamples: number;
  successCount: number;
  availabilityPct: number;
  avgLatencyMs: number;
  avgTcpConnectMs: number;
  p50LatencyMs: number;
  p95LatencyMs: number;
  p99LatencyMs: number;
  maxLatencyMs: number;
  apdexScore: number;
}

export interface TimeSeriesPointDto {
  bucketUtc: string;
  label: string;
  sampleCount: number;
  successRatePct: number;
  avgLatencyMs: number;
  p95LatencyMs: number;
  avgTcpConnectMs: number;
}

export interface IncidentDto {
  id: string;
  endpointId: string;
  endpointCode: string;
  endpointName: string;
  severity: string;
  status: string;
  title: string;
  rootCauseSummary: string;
  triggeredByFailureCount: number;
  peakLatencyMs: number | null;
  openedAtUtc: string;
  acknowledgedAtUtc: string | null;
  acknowledgedBy: string | null;
  resolvedAtUtc: string | null;
}

export interface IngestionChannelStatsDto {
  totalEnqueued: number;
  totalFlushed: number;
  totalBatches: number;
  droppedCount: number;
  currentQueueDepth: number;
  lastBatchDurationMs: number;
  lastFlushedAtUtc: string | null;
}

export interface BatchFlushEventDto {
  batchSize: number;
  flushDurationMs: number;
  totalFlushed: number;
  queueDepth: number;
  flushedAtUtc: string;
}

export interface TelemetryOverviewDto {
  windowMinutes: number;
  totalEndpoints: number;
  healthyCount: number;
  degradedCount: number;
  downCount: number;
  activeIncidentsCount: number;
  globalAvailabilityPct: number;
  globalP50LatencyMs: number;
  globalP95LatencyMs: number;
  globalP99LatencyMs: number;
  samplesInWindow: number;
  ingestionStats: IngestionChannelStatsDto;
  endpoints: EndpointPercentileMetricsDto[];
  latencySeries: TimeSeriesPointDto[];
}

export interface AlertChannelDto {
  id: string;
  name: string;
  channelType: AlertChannelType;
  targetUrl: string;
  signingSecretPreview: string;
  minSeverity: IncidentSeverity;
  cooldownMinutes: number;
  isEnabled: boolean;
  lastNotifiedAtUtc: string | null;
  createdAtUtc: string;
}

export interface CreateAlertChannelRequest {
  name: string;
  channelType: AlertChannelType;
  targetUrl: string;
  signingSecret: string;
  minSeverity: IncidentSeverity;
  cooldownMinutes: number;
  isEnabled: boolean;
}

export interface AlertDispatchLogDto {
  id: number;
  alertChannelId: string;
  channelName: string;
  channelType: string;
  incidentId: string | null;
  eventType: string;
  payloadJson: string;
  signatureHeader: string;
  httpStatusCode: number | null;
  succeeded: boolean;
  durationMs: number;
  dispatchedAtUtc: string;
}

export interface UpsertSloPolicyRequest {
  name: string;
  targetAvailabilityPct: number;
  targetP95LatencyMs: number;
  windowDays: number;
  fastBurnThreshold: number;
  slowBurnThreshold: number;
  isEnabled: boolean;
}

export interface MultiWindowBurnRateDto {
  shortFastBurnRate: number;
  longFastBurnRate: number;
  shortSlowBurnRate: number;
  longSlowBurnRate: number;
  fastBurnAlertActive: boolean;
  slowBurnAlertActive: boolean;
  alertLevel: BurnRateAlertLevel;
}

export interface SloComplianceStatusDto {
  policyId: string;
  endpointId: string;
  endpointCode: string;
  endpointName: string;
  policyName: string;
  targetAvailabilityPct: number;
  targetP95LatencyMs: number;
  windowDays: number;
  fastBurnThreshold: number;
  slowBurnThreshold: number;
  isEnabled: boolean;
  totalSamples: number;
  failedSamples: number;
  observedAvailabilityPct: number;
  observedP95LatencyMs: number;
  errorBudgetMinutes: number;
  errorBudgetConsumedMinutes: number;
  errorBudgetRemainingPct: number;
  burnRate: number;
  latencySloMet: boolean;
  availabilitySloMet: boolean;
  complianceState: SloComplianceState;
  isInMaintenance: boolean;
  evaluatedAtUtc: string;
  multiWindowBurnRate?: MultiWindowBurnRateDto | null;
}

export interface CreateMaintenanceWindowRequest {
  endpointId: string | null;
  title: string;
  reason: string;
  startsAtUtc: string;
  endsAtUtc: string;
  createdBy: string;
}

export interface MaintenanceWindowDto {
  id: string;
  endpointId: string | null;
  endpointCode: string | null;
  endpointName: string | null;
  isGlobal: boolean;
  title: string;
  reason: string;
  startsAtUtc: string;
  endsAtUtc: string;
  createdBy: string;
  isCancelled: boolean;
  isCurrentlyActive: boolean;
  status: MaintenanceWindowStatus;
  createdAtUtc: string;
}

export interface LatencyAnomaly {
  endpointId: string;
  endpointName: string;
  latestLatencyMs: number;
  baselineMeanMs: number;
  baselineStdDevMs: number;
  zScore: number;
  severity: AnomalySeverity;
  sampleCount: number;
  detectedAtUtc: string;
}

export interface AnomalySummary {
  evaluatedEndpoints: number;
  warningCount: number;
  criticalCount: number;
  anomalies: LatencyAnomaly[];
}

