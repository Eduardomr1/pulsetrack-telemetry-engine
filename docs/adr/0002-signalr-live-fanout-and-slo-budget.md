# SignalR Live Fan-Out and Multi-Window SLO Error Budget

We stream live probe samples, incident transitions, and batch-flush statistics to the React console over ASP.NET Core SignalR (`/hubs/telemetry`), with standalone `PulseTrack.Worker` nodes relaying events to `PulseTrack.Api` via best-effort HTTP calls while writing batches directly to SQL Server. Rolling SLO Error Budgets and Google SRE two-window burn rates (fast 5m/1h and slow 30m/6h windows) are computed over `ProbeSamples` via Dapper and `SloPolicy` domain logic, while active `MaintenanceWindow` records suppress incident creation and webhook alerts without halting telemetry ingestion.

## Considered Options

- **Client polling over REST**: Rejected because high-frequency polling for a live firehose creates redundant SQL queries and adds visible UI latency.
- **Redis SignalR backplane between Worker and API**: Rejected for now to avoid an extra stateful service when best-effort HTTP relay suffices and degrades cleanly during API restarts.
- **Single-window burn-rate alerting**: Rejected because a single short window triggers false positives on transient network blips, while a single long window detects severe outages too slowly.

## Consequences

- If `PulseTrack.Api` restarts, worker-to-API live relay frames are dropped without affecting SQL Server batch persistence or incident state.
- Evaluating two-window burn rates requires reading short and long lookback windows (5m, 30m, 1h, 6h) in addition to the full rolling SLO window, making time-indexed scans on `(EndpointId, RecordedAtUtc)` essential.
