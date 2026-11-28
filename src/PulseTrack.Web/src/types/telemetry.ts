export type ProbeProtocol = "Http" | "Https" | "Tcp";
export type HealthState = "Unknown" | "Healthy" | "Degraded" | "Down";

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
