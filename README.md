# PulseTrack Telemetry Engine — Real-Time API & TCP Socket Observability Platform

[![.NET 9](https://img.shields.io/badge/.NET-9.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![SignalR WebSockets](https://img.shields.io/badge/ASP.NET%20Core-SignalR-512BD4?logo=dotnet&logoColor=white)](https://learn.microsoft.com/aspnet/core/signalr/introduction)
[![React 19 + TypeScript](https://img.shields.io/badge/React%2019-TypeScript%20%2B%20Vite-38bdf8?logo=react&logoColor=white)](https://react.dev/)
[![SQL Server 2022 Time-Series](https://img.shields.io/badge/SQL%20Server-Time--Series%20%2B%20TVP-CC2927?logo=microsoftsqlserver&logoColor=white)](https://www.microsoft.com/sql-server)
[![License: MIT](https://img.shields.io/badge/License-MIT-10b981.svg)](#license)

**PulseTrack Telemetry Engine** (`pulsetrack-telemetry-engine`) is a high-throughput distributed observability platform built with **.NET 9 Worker Services**, **ASP.NET Core Web API + SignalR**, **Microsoft SQL Server 2022 Time-Series TVP Batch Ingestion**, and a reactive **React 19 + TypeScript SPA**.

It monitors both **HTTP/HTTPS APIs** (measuring exact DNS lookup, TCP 3-way handshake, TTFB, total latency, and status validation via custom `SocketsHttpHandler.ConnectCallback`) and **raw TCP sockets** (`TcpClient`) concurrently, detects SLA breaches and outages automatically, persists telemetry in atomic SQL Server batches, and streams live probe frames to connected browsers over **SignalR WebSockets**.

---

## Architecture Overview

```mermaid
flowchart LR
    subgraph Targets["Monitored Targets"]
        HTTP["HTTP / HTTPS APIs"]
        TCP["Raw TCP Sockets<br/>(SQL, Redis, Gateways)"]
    end

    subgraph WorkerTier["Concurrent Probing & Ingestion (.NET 9)"]
        SCHED["PulseTrack.Worker<br/>Parallel.ForEachAsync<br/>TcpClient + SocketsHttpHandler"]
        CHAN["Bounded Channel&lt;ProbeSample&gt;<br/>Backpressure + Time/Size Batching"]
    end

    subgraph DataTier["Time-Series Persistence"]
        SQL[("Microsoft SQL Server 2022<br/>TVP usp_IngestProbeBatch<br/>Clustered Time-Series + Columnstore")]
    end

    subgraph ApiTier["API & Real-Time Streaming"]
        API["PulseTrack.Api<br/>REST /api/v1 • Dapper P50/P95/P99<br/>RFC 7807 ProblemDetails"]
        HUB["SignalR Hub<br/>/hubs/telemetry"]
    end

    subgraph Client["Observability Console"]
        SPA["PulseTrack.Web<br/>React 19 + TypeScript + Vite<br/>Live Firehose • SVG Latency Charts"]
    end

    SCHED -- "TCP SYN-ACK / HTTP GET" --> HTTP
    SCHED -- "TCP Connect" --> TCP
    SCHED --> CHAN
    CHAN -- "Single-Roundtrip TVP Batch" --> SQL
    SCHED -- "Live Event Relay" --> HUB
    API -- "Dapper Percentiles & Rollups" --> SQL
    SPA -- "REST /api/v1" --> API
    HUB -- "WebSocket Push" --> SPA
```

---

## Key Engineering Highlights

| Capability | Technical Implementation |
| --- | --- |
| **Instrumented TCP & HTTP Probing** | `TcpSocketProbeExecutor` (`TcpClient` + `Dns.GetHostAddressesAsync`) and `HttpEndpointProbeExecutor` (`IHttpClientFactory` with `SocketsHttpHandler.ConnectCallback` + `AsyncLocal<ProbeTimingContext>`) capture exact **DNS ms, TCP handshake ms, TTFB ms, total ms**, and structured socket error categories. |
| **Lock-Free Bounded Batch Pipeline** | `TelemetryIngestionChannel` (`System.Threading.Channels.Channel<ProbeSample>`) absorbs concurrent probe bursts with `DropOldest` backpressure and coalesces samples by size (`MaxBatchSize`) or time window (`BatchFlushIntervalMs`). |
| **SQL Server Time-Series Optimization** | `telemetry.ProbeSamples` uses a `PAGE`-compressed **Clustered Index on `(RecordedAtUtc, EndpointId, Id)`**, a covering `(EndpointId, RecordedAtUtc DESC)` index, and a **Non-Clustered Columnstore Index (`NCCI_ProbeSamples_Analytics`)**. Writes execute in one round-trip via **Table-Valued Parameter (`telemetry.ProbeSampleBatchType`)** inside `telemetry.usp_IngestProbeBatch`, atomically maintaining `telemetry.EndpointHourlyRollups`. |
| **Real-Time SignalR Streaming** | Strongly typed `TelemetryHub` (`/hubs/telemetry`) pushes `ReceiveProbeSample`, `ReceiveIncidentUpdate`, and `ReceiveBatchFlushStats` to the React SPA with automatic reconnection. |
| **Automated Incident State Machine** | `MonitoredEndpoint.RecordProbeOutcome(...)` tracks consecutive failures and SLA latency thresholds, automatically opening `Critical`/`Warning` incidents and auto-resolving them upon healthy recovery. |
| **SRE Percentiles & Apdex** | Dapper analytics & SQL Server `PERCENTILE_CONT` stored procedure (`telemetry.usp_GetEndpointPercentiles`) compute exact `P50`, `P95`, `P99`, SLA Availability %, and Apdex scores. |
| **RFC 7807 ProblemDetails** | Centralized `GlobalExceptionHandler` (`IExceptionHandler`) + `FluentValidationActionFilter` emitting `application/problem+json` with `traceId` and `errorCode`. |

---

## Quick Start

### Option A — Full Docker Compose Stack (SQL Server + Worker + API + React SPA)

```bash
cp .env.example .env
docker compose up --build
```

- **React Telemetry Console:** `http://localhost:5250`
- **ASP.NET Core API & Swagger UI:** `http://localhost:5150/swagger`
- **SignalR WebSocket Hub:** `ws://localhost:5150/hubs/telemetry`
- **Health Check:** `http://localhost:5150/health`

### Option B — Local Development (.NET 9 + Node 22 + SQL Server LocalDB)

1. Apply the idempotent SQL Server Time-Series scripts:
   ```powershell
   sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -i database/01_schema_timeseries.sql
   sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -i database/02_stored_procedures_and_tvp.sql
   sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -i database/03_seed_data.sql
   ```
   *(Or apply reproducible EF Core 9 migrations: `dotnet tool restore && dotnet ef database update --project src/PulseTrack.Infrastructure --startup-project src/PulseTrack.Infrastructure`)*
2. Start the API (includes embedded probe scheduler by default):
   ```bash
   dotnet run --project src/PulseTrack.Api
   ```
3. Start the React SPA:
   ```bash
   cd src/PulseTrack.Web
   npm install
   npm run dev
   ```
   Open `http://localhost:5173`.

---

## API & SignalR Reference

| Method / Event | Route / Hub Event | Description |
| --- | --- | --- |
| `GET` | `/api/v1/telemetry/overview?windowMinutes=60` | Global SLA availability, P50/P95/P99, ingestion channel stats, endpoint matrix & bucketed time-series |
| `GET` | `/api/v1/telemetry/metrics?windowMinutes=60` | Per-endpoint percentiles, TCP handshake average & Apdex score |
| `GET` | `/api/v1/telemetry/timeseries?windowMinutes=60&bucketMinutes=5` | Time-bucketed latency & success-rate series |
| `GET` | `/api/v1/telemetry/samples/recent?limit=50` | Latest individual DNS/TCP/TTFB probe samples |
| `POST` | `/api/v1/telemetry/batch` | High-throughput batch ingestion endpoint (`202 Accepted`, up to 5,000 samples/request) |
| `GET/POST/PUT/DELETE` | `/api/v1/endpoints` | Manage HTTP, HTTPS, and raw TCP socket targets |
| `POST` | `/api/v1/endpoints/{id}/probe` | Execute an immediate on-demand probe and push via SignalR |
| `GET/POST` | `/api/v1/incidents` | List incidents, `/{id}/acknowledge`, and `/{id}/resolve` |
| `SignalR` | `/hubs/telemetry` -> `ReceiveProbeSample` | Live probe telemetry packet stream |
| `SignalR` | `/hubs/telemetry` -> `ReceiveIncidentUpdate` | Live incident creation/ack/auto-resolution notifications |
| `SignalR` | `/hubs/telemetry` -> `ReceiveBatchFlushStats` | Live SQL batch flush throughput metrics |

---

## Testing

```bash
# Backend Unit + End-to-End Integration Tests (includes live TcpListener & SignalR client verification)
dotnet test PulseTrack.sln --configuration Release --verbosity normal

# Frontend Vitest Unit Tests & Production TypeScript Build
cd src/PulseTrack.Web && npm test && npm run build
```

---

## Architectural Decision Records (ADRs)

1. **ADR-01: Bounded `Channel<T>` + TVP Batch Writes** — Decouples high-concurrency socket/HTTP probing from SQL Server I/O so bursts of hundreds of probes flush in a single `telemetry.usp_IngestProbeBatch` round-trip rather than opening hundreds of competing single-row transactions.
2. **ADR-02: Non-Pooled `SocketsHttpHandler` with Custom `ConnectCallback`** — Disabling connection pooling (`PooledConnectionLifetime = TimeSpan.Zero`) on the probe client guarantees every health check measures fresh DNS resolution and TCP 3-way handshake latency instead of hiding network regressions behind reused keep-alive sockets.
3. **ADR-03: Dual-Mode Probing (Embedded vs. Dedicated Worker)** — Single-process development runs the probe scheduler inside `PulseTrack.Api`, while production Docker Compose scales out dedicated `PulseTrack.Worker` nodes that write batches directly to SQL Server and relay lightweight SignalR frames to `PulseTrack.Api`.

---

## License

MIT License — Developed by **Eduardo Maytorena**.
