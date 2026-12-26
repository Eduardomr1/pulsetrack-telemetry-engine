# PulseTrack Telemetry Engine

PulseTrack Telemetry Engine monitors HTTP/HTTPS APIs and raw TCP socket services in real time, aggregates latency and availability telemetry, manages automated incidents and alert dispatches, and evaluates rolling Service Level Objectives.

## Probing & Ingestion

**Monitored Endpoint**:
An HTTP, HTTPS, or raw TCP network target registered for periodic health and latency checks under a configured timeout, interval, and degradation threshold.
_Avoid_: Target, service, host, monitor

**Probe Sample**:
A single timed measurement emitted for a **Monitored Endpoint**, capturing DNS lookup, TCP handshake, time-to-first-byte, total latency, outcome, and error category.
_Avoid_: Telemetry frame, ping, check result, metric point

**Ingestion Channel**:
A bounded in-memory buffer that decouples concurrent probing from durable telemetry persistence.
_Avoid_: Queue, message bus, stream buffer

**Backpressure Policy**:
The overflow rule applied when the **Ingestion Channel** reaches capacity, dropping the oldest unpersisted **Probe Samples** to keep memory bounded and probing uninterrupted.
_Avoid_: Rate limit, throttling, dead-letter queue

**Ingestion Batch**:
A coalesced group of **Probe Samples** drained from the **Ingestion Channel** by batch-size limit or flush-time window and persisted atomically.
_Avoid_: Chunk, bulk payload, write packet

**Hourly Rollup**:
A one-hour pre-aggregated summary of sample counts, successes, failures, and latency bounds maintained for a **Monitored Endpoint** alongside raw **Probe Samples**.
_Avoid_: Downsampled bucket, archive row, summary cache

## Incidents & Alerting

**Telemetry Incident**:
An active or historical reliability event opened when a **Monitored Endpoint** breaches its consecutive failure or latency degradation threshold, and resolved upon healthy recovery or operator action.
_Avoid_: Outage, alarm, ticket, issue

**Alert Channel**:
A configured outbound notification destination gated by minimum severity and a per-channel cooldown period.
_Avoid_: Webhook target, notifier, integration, alert rule

**Alert Dispatch**:
An audited outbound delivery attempt of a signed **Telemetry Incident** notification to an **Alert Channel**.
_Avoid_: Notification log, webhook call, alert event

**Maintenance Window**:
A scheduled time interval—either global or scoped to one **Monitored Endpoint**—during which **Telemetry Incident** creation and outbound **Alert Dispatches** are suppressed while probing continues.
_Avoid_: Silence, mute rule, blackout period

## Reliability & SLOs

**SLO Policy**:
A rolling availability and P95 latency objective bound to a **Monitored Endpoint**, configured with slow and fast **Burn Rate** thresholds.
_Avoid_: SLA rule, reliability target, budget config

**Error Budget**:
The total allowable downtime or failure fraction granted by an **SLO Policy** over its rolling compliance window.
_Avoid_: Failure allowance, downtime quota

**Burn Rate**:
The ratio of an observed error rate to the error rate permitted by an **SLO Policy**; a value of 1.0 exhausts the **Error Budget** across the full window, while higher values accelerate exhaustion.
_Avoid_: Error velocity, budget drain rate

**Multi-Window Burn-Rate Alert**:
A two-window reliability evaluation pairing a short and long lookback window (such as 5m/1h for fast burn and 30m/6h for slow burn) that triggers only when both windows exceed their **Burn Rate** threshold.
_Avoid_: Threshold alert, rolling alarm

**Latency Anomaly**:
A statistically significant latency spike on a **Monitored Endpoint** whose rolling Z-score crosses the warning or critical standard-deviation threshold.
_Avoid_: Spike, outlier, regression
