import { expect, test, type Page } from "@playwright/test";

const MOCK_OVERVIEW = {
  windowMinutes: 60,
  totalEndpoints: 4,
  healthyCount: 3,
  degradedCount: 1,
  downCount: 0,
  activeIncidentsCount: 1,
  globalAvailabilityPct: 99.82,
  globalP50LatencyMs: 38.4,
  globalP95LatencyMs: 142.6,
  globalP99LatencyMs: 284.1,
  samplesInWindow: 1420,
  ingestionStats: {
    totalEnqueued: 1420,
    totalFlushed: 1420,
    totalBatches: 48,
    droppedCount: 0,
    currentQueueDepth: 0,
    lastBatchDurationMs: 6.4,
    lastFlushedAtUtc: "2026-12-06T18:00:00Z"
  },
  endpoints: [
    {
      endpointId: "ep-1",
      code: "PAY-GW-01",
      name: "Payments API Gateway",
      protocol: "Https",
      environmentTag: "Production",
      currentHealthState: "Degraded",
      totalSamples: 420,
      successCount: 418,
      availabilityPct: 99.52,
      avgLatencyMs: 96.2,
      avgTcpConnectMs: 11.8,
      p50LatencyMs: 48.0,
      p95LatencyMs: 245.5,
      p99LatencyMs: 412.0,
      maxLatencyMs: 480.0,
      apdexScore: 0.91
    },
    {
      endpointId: "ep-2",
      code: "SQL-PRI-01",
      name: "Primary SQL Server Cluster",
      protocol: "Tcp",
      environmentTag: "Production",
      currentHealthState: "Healthy",
      totalSamples: 500,
      successCount: 500,
      availabilityPct: 100.0,
      avgLatencyMs: 8.4,
      avgTcpConnectMs: 4.1,
      p50LatencyMs: 7.2,
      p95LatencyMs: 14.9,
      p99LatencyMs: 21.3,
      maxLatencyMs: 29.0,
      apdexScore: 0.99
    }
  ],
  latencySeries: [
    { bucketUtc: "2026-12-06T17:30:00Z", label: "17:30", sampleCount: 240, successRatePct: 99.9, avgLatencyMs: 42, p95LatencyMs: 110, avgTcpConnectMs: 8 },
    { bucketUtc: "2026-12-06T17:45:00Z", label: "17:45", sampleCount: 260, successRatePct: 99.6, avgLatencyMs: 68, p95LatencyMs: 195, avgTcpConnectMs: 12 },
    { bucketUtc: "2026-12-06T18:00:00Z", label: "18:00", sampleCount: 250, successRatePct: 99.8, avgLatencyMs: 54, p95LatencyMs: 143, avgTcpConnectMs: 9 }
  ]
};

const MOCK_ANOMALIES = {
  evaluatedEndpoints: 4,
  warningCount: 1,
  criticalCount: 1,
  anomalies: [
    {
      endpointId: "ep-1",
      endpointName: "Payments API Gateway",
      latestLatencyMs: 418.0,
      baselineMeanMs: 52.0,
      baselineStdDevMs: 87.1,
      zScore: 4.2,
      severity: "Critical",
      sampleCount: 36,
      detectedAtUtc: "2026-12-06T18:00:00Z"
    },
    {
      endpointId: "ep-3",
      endpointName: "Auth Token Broker",
      latestLatencyMs: 188.0,
      baselineMeanMs: 84.0,
      baselineStdDevMs: 43.3,
      zScore: 2.4,
      severity: "Warning",
      sampleCount: 30,
      detectedAtUtc: "2026-12-06T18:00:00Z"
    }
  ]
};

const MOCK_ENDPOINTS = [
  {
    id: "ep-1",
    code: "PAY-GW-01",
    name: "Payments API Gateway",
    protocol: "Https",
    target: "https://payments.internal/health",
    port: null,
    expectedStatusCode: 200,
    timeoutMs: 4000,
    intervalSeconds: 15,
    degradedThresholdMs: 250,
    consecutiveFailureThreshold: 3,
    environmentTag: "Production",
    regionTag: "us-west-2",
    isEnabled: true,
    currentHealthState: "Degraded",
    consecutiveFailures: 0,
    lastProbedAtUtc: "2026-12-06T18:00:00Z",
    lastLatencyMs: 418.0
  }
];

const MOCK_INCIDENTS = [
  {
    id: "inc-1",
    endpointId: "ep-1",
    endpointCode: "PAY-GW-01",
    endpointName: "Payments API Gateway",
    severity: "Critical",
    status: "Open",
    title: "P95 Latency SLA Breach (>250ms)",
    rootCauseSummary: "Sustained TTFB elevation on upstream settlement node.",
    triggeredByFailureCount: 3,
    peakLatencyMs: 418.0,
    openedAtUtc: "2026-12-06T17:52:00Z",
    acknowledgedAtUtc: null,
    acknowledgedBy: null,
    resolvedAtUtc: null
  }
];

const MOCK_SLO_STATUS = [
  {
    policyId: "slo-1",
    endpointId: "ep-1",
    endpointCode: "PAY-GW-01",
    endpointName: "Payments API Gateway",
    policyName: "Tier-1 Payments 30d SLO",
    targetAvailabilityPct: 99.9,
    targetP95LatencyMs: 250,
    windowDays: 30,
    fastBurnThreshold: 6.0,
    slowBurnThreshold: 2.0,
    isEnabled: true,
    totalSamples: 4200,
    failedSamples: 8,
    observedAvailabilityPct: 99.81,
    observedP95LatencyMs: 245.5,
    errorBudgetMinutes: 43.2,
    errorBudgetConsumedMinutes: 18.4,
    errorBudgetRemainingPct: 57.4,
    burnRate: 2.6,
    latencySloMet: true,
    availabilitySloMet: false,
    complianceState: "Burning",
    isInMaintenance: false,
    evaluatedAtUtc: "2026-12-06T18:00:00Z"
  }
];

const MOCK_MAINTENANCE = [
  {
    id: "mw-1",
    endpointId: null,
    endpointCode: null,
    endpointName: null,
    isGlobal: true,
    title: "Planned Database Failover Drill",
    reason: "Quarterly SQL Server AG switchover validation",
    startsAtUtc: "2026-12-06T17:30:00Z",
    endsAtUtc: "2026-12-06T19:30:00Z",
    createdBy: "SRE On-Call",
    isCancelled: false,
    isCurrentlyActive: true,
    status: "Active",
    createdAtUtc: "2026-12-06T17:00:00Z"
  }
];

async function mockPulseTrackApi(page: Page) {
  await page.route("**/hubs/telemetry**", (route) => route.abort());
  await page.route("**/api/v1/telemetry/overview**", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(MOCK_OVERVIEW) })
  );
  await page.route("**/api/v1/telemetry/anomalies**", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(MOCK_ANOMALIES) })
  );
  await page.route("**/api/v1/telemetry/samples/recent**", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([]) })
  );
  await page.route("**/api/v1/endpoints", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(MOCK_ENDPOINTS) })
  );
  await page.route("**/api/v1/incidents", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(MOCK_INCIDENTS) })
  );
  await page.route("**/api/v1/alerts/channels", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([]) })
  );
  await page.route("**/api/v1/alerts/dispatches**", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([]) })
  );
  await page.route("**/api/v1/slo/status**", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(MOCK_SLO_STATUS) })
  );
  await page.route("**/api/v1/maintenance**", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(MOCK_MAINTENANCE) })
  );
}

test.describe("PulseTrack Telemetry Console E2E", () => {
  test.beforeEach(async ({ page }) => {
    await mockPulseTrackApi(page);
    await page.goto("/");
  });

  test("renders live telemetry dashboard KPIs, SVG chart, and CSV export link", async ({ page }) => {
    await expect(page.getByRole("heading", { name: "Telemetry Command Center" })).toBeVisible();
    await expect(page.getByText("99.82%")).toBeVisible();
    await expect(page.getByText("142.6 ms")).toBeVisible();
    await expect(page.getByRole("img", { name: "Latency time series chart" })).toBeVisible();
    await expect(page.getByText("PAY-GW-01")).toBeVisible();
    await expect(page.getByText("SQL-PRI-01")).toBeVisible();

    const exportLink = page.getByRole("link", { name: "Export CSV" });
    await expect(exportLink).toHaveAttribute("href", "/api/v1/telemetry/export/csv?windowMinutes=60");
  });

  test("displays statistical Z-score anomaly monitor strip with Critical and Warning chips", async ({ page }) => {
    const anomalyStrip = page.getByRole("region", { name: "Latency Anomalies" });
    await expect(anomalyStrip).toBeVisible();
    await expect(anomalyStrip.getByText("1 Critical")).toBeVisible();
    await expect(anomalyStrip.getByText("1 Warning")).toBeVisible();
    await expect(anomalyStrip.getByText("Payments API Gateway")).toBeVisible();
    await expect(anomalyStrip.getByText("+4.2σ")).toBeVisible();
    await expect(anomalyStrip.getByText("Auth Token Broker")).toBeVisible();
    await expect(anomalyStrip.getByText("+2.4σ")).toBeVisible();
  });

  test("switches to SLO & Maintenance tab and shows error budget burn-rate and active silence", async ({ page }) => {
    await page.getByRole("button", { name: /SLO & Maintenance/i }).click();

    await expect(page.getByRole("heading", { name: /SLO Error-Budget Burn Rate/i })).toBeVisible();
    await expect(page.getByText("SILENCING ACTIVE")).toBeVisible();
    await expect(page.getByText("Tier-1 Payments 30d SLO")).toBeVisible();
    await expect(page.getByText("57.4%").first()).toBeVisible();
    await expect(page.getByText("2.6x").first()).toBeVisible();
    await expect(page.getByRole("progressbar")).toBeVisible();
  });

  test("switches to Incidents tab and updates CSV export link with status filter", async ({ page }) => {
    await page.getByRole("button", { name: /Incidents/i }).click();

    await expect(page.getByRole("heading", { name: /Incident Response & SLA Audit Log/i })).toBeVisible();
    await expect(page.getByText("P95 Latency SLA Breach (>250ms)")).toBeVisible();

    const exportLink = page.getByRole("link", { name: "Export CSV" });
    await expect(exportLink).toHaveAttribute("href", "/api/v1/incidents/export/csv");

    await page.locator("select.select").selectOption("Open");
    await expect(exportLink).toHaveAttribute("href", "/api/v1/incidents/export/csv?status=Open");
  });
});
