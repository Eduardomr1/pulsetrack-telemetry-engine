using System.Diagnostics;
using PulseTrack.Api.Observability;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;
using PulseTrack.Application.Services;

namespace PulseTrack.Api.BackgroundServices;

public sealed class BatchFlushBackgroundService(
    IServiceScopeFactory scopeFactory,
    ITelemetryIngestionChannel channel,
    ITelemetryBroadcaster broadcaster,
    PulseTrackMetrics metrics,
    IConfiguration configuration,
    ILogger<BatchFlushBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var maxBatchSize = configuration.GetValue("Telemetry:MaxBatchSize", 100);
        var flushDelayMs = configuration.GetValue("Telemetry:BatchFlushIntervalMs", 2000);

        await foreach (var batch in channel.ReadBatchesAsync(maxBatchSize, TimeSpan.FromMilliseconds(flushDelayMs), stoppingToken))
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var scope = scopeFactory.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<IProbeSampleStore>();
                var persisted = await store.BulkInsertAsync(batch, stoppingToken);
                sw.Stop();

                channel.RecordBatchFlushed(persisted, sw.Elapsed.TotalMilliseconds);
                metrics.RecordBatchFlush(persisted, sw.Elapsed.TotalMilliseconds, succeeded: true);
                var stats = channel.GetStats();

                await broadcaster.BroadcastBatchFlushAsync(
                    new BatchFlushEventDto(persisted, Math.Round(sw.Elapsed.TotalMilliseconds, 2), stats.TotalFlushed, stats.CurrentQueueDepth, DateTime.UtcNow),
                    stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                sw.Stop();
                metrics.RecordBatchFlush(batch.Count, sw.Elapsed.TotalMilliseconds, succeeded: false);
                logger.LogError(ex, "Failed to flush telemetry batch of {Count} samples.", batch.Count);
            }
        }
    }
}

public sealed class ProbeSchedulerBackgroundService(
    IServiceScopeFactory scopeFactory,
    IProbeExecutor probeExecutor,
    IConfiguration configuration,
    ILogger<ProbeSchedulerBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Worker:EmbeddedProbeSchedulerEnabled", true))
        {
            logger.LogInformation("Embedded probe scheduler disabled; delegating active probing to standalone PulseTrack.Worker nodes.");
            return;
        }

        var maxConcurrency = Math.Clamp(configuration.GetValue("Worker:MaxConcurrency", 16), 1, 64);
        var tickSeconds = Math.Clamp(configuration.GetValue("Worker:SchedulerTickSeconds", 3), 1, 30);
        var nodeName = configuration["Worker:NodeName"] ?? $"api-embedded-{Environment.MachineName}";

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(tickSeconds));
        logger.LogInformation("Embedded telemetry probe scheduler started (Node: {Node}, MaxConcurrency: {Max}).", nodeName, maxConcurrency);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var listScope = scopeFactory.CreateScope();
                var repo = listScope.ServiceProvider.GetRequiredService<IMonitoredEndpointRepository>();
                var enabledEndpoints = await repo.GetAllAsync(onlyEnabled: true, stoppingToken);
                var now = DateTime.UtcNow;

                var dueIds = enabledEndpoints
                    .Where(e => e.IsDueForProbe(now))
                    .Select(e => e.Id)
                    .ToList();

                if (dueIds.Count == 0)
                {
                    continue;
                }

                await Parallel.ForEachAsync(
                    dueIds,
                    new ParallelOptions { MaxDegreeOfParallelism = maxConcurrency, CancellationToken = stoppingToken },
                    async (endpointId, ct) =>
                    {
                        using var probeScope = scopeFactory.CreateScope();
                        var scopedRepo = probeScope.ServiceProvider.GetRequiredService<IMonitoredEndpointRepository>();
                        var orchestrator = probeScope.ServiceProvider.GetRequiredService<ITelemetryOrchestratorService>();

                        var endpoint = await scopedRepo.GetByIdAsync(endpointId, ct);
                        if (endpoint is null || !endpoint.IsEnabled)
                        {
                            return;
                        }

                        var sample = await probeExecutor.ExecuteProbeAsync(endpoint, nodeName, ct);
                        await orchestrator.ProcessExecutedSampleAsync(endpoint, sample, persistImmediately: false, ct);
                    });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Probe scheduler tick encountered an error.");
            }
        }
    }
}
