# Bounded Channel Backpressure and TVP Batch Ingestion

We decouple concurrent HTTP/TCP probing from SQL Server writes with a bounded `Channel<ProbeSample>` (`DropOldest`, single reader, multiple writers) that coalesces samples by size (`MaxBatchSize`) or time window (`BatchFlushIntervalMs`) and flushes each batch in a single round-trip via SQL Server Table-Valued Parameter (`telemetry.usp_IngestProbeBatch`), atomically updating `telemetry.EndpointHourlyRollups` (with `SqlBulkCopy` fallback when the stored procedure is absent and transactional Dapper batching on SQLite). Under database saturation, dropping the oldest unpersisted samples preserves live probing and bounded memory instead of stalling workers or exhausting heap.

## Considered Options

- **Per-probe EF Core `SaveChangesAsync`**: Rejected because concurrent probe bursts open competing single-row transactions and saturate SQL Server connection pools and transaction logs.
- **Unbounded channel or `BoundedChannelFullMode.Wait`**: Rejected because prolonged SQL Server slowdowns would either grow memory unboundedly or block probe schedulers, masking real-time outages in SignalR.
- **External broker (Kafka / RabbitMQ)**: Rejected to avoid mandatory distributed broker infrastructure for a self-contained `.NET 9` + SQL Server deployment.

## Consequences

- Samples may be dropped under sustained SQL Server backpressure; the ingestion channel must expose real-time queue depth, dropped counts, flush failures, and batch flush latency as OpenTelemetry metrics so operators see degradation immediately.
- Downstream analytics and SLO queries must tolerate brief ingestion lag bounded by `BatchFlushIntervalMs`.
