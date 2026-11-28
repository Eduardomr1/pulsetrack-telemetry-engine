using System.Diagnostics;
using System.Net.Http.Json;
using PulseTrack.Application;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;
using PulseTrack.Application.Services;
using PulseTrack.Infrastructure;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddHttpClient("SignalRRelay", client =>
{
    var apiBase = builder.Configuration["Relay:ApiBaseUrl"] ?? "http://localhost:5150";
    client.BaseAddress = new Uri(apiBase.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(5);
});

builder.Services.AddSingleton<ITelemetryBroadcaster, HttpRelayTelemetryBroadcaster>();
builder.Services.AddHostedService<WorkerBatchFlushService>();
builder.Services.AddHostedService<DistributedProbeWorker>();

var host = builder.Build();
await host.RunAsync();

public sealed class HttpRelayTelemetryBroadcaster(
    IHttpClientFactory httpClientFactory,
    ILogger<HttpRelayTelemetryBroadcaster> logger) : ITelemetryBroadcaster
{
    public async Task BroadcastProbeSampleAsync(LiveProbeEventDto probeEvent, CancellationToken cancellationToken = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("SignalRRelay");
            await client.PostAsJsonAsync("api/v1/telemetry/relay/sample", probeEvent, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "SignalR relay unavailable for live sample broadcast.");
        }
    }

    public async Task BroadcastIncidentUpdateAsync(IncidentDto incident, CancellationToken cancellationToken = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("SignalRRelay");
            await client.PostAsJsonAsync("api/v1/telemetry/relay/incident", incident, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "SignalR relay unavailable for incident broadcast.");
        }
    }

    public Task BroadcastBatchFlushAsync(BatchFlushEventDto batchEvent, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

public sealed class WorkerBatchFlushService(
    IServiceScopeFactory scopeFactory,
    ITelemetryIngestionChannel channel,
    IConfiguration configuration,
    ILogger<WorkerBatchFlushService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var maxBatchSize = configuration.GetValue("Telemetry:MaxBatchSize", 200);
        var flushDelayMs = configuration.GetValue("Telemetry:BatchFlushIntervalMs", 1500);

        await foreach (var batch in channel.ReadBatchesAsync(maxBatchSize, TimeSpan.FromMilliseconds(flushDelayMs), stoppingToken))
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var scope = scopeFactory.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<IProbeSampleStore>();
                var inserted = await store.BulkInsertAsync(batch, stoppingToken);
                sw.Stop();
                channel.RecordBatchFlushed(inserted, sw.Elapsed.TotalMilliseconds);
                logger.LogInformation("Flushed {Count} probe samples to SQL Server in {Ms:F1} ms.", inserted, sw.Elapsed.TotalMilliseconds);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Worker failed flushing telemetry batch of {Count} samples.", batch.Count);
            }
        }
    }
}

public sealed class DistributedProbeWorker(
    IServiceScopeFactory scopeFactory,
    IProbeExecutor probeExecutor,
    IConfiguration configuration,
    ILogger<DistributedProbeWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var nodeName = configuration["Worker:NodeName"] ?? $"pulsetrack-worker-{Environment.MachineName}";
        var maxConcurrency = Math.Clamp(configuration.GetValue("Worker:MaxConcurrency", 24), 1, 128);
        var tickSeconds = Math.Clamp(configuration.GetValue("Worker:SchedulerTickSeconds", 3), 1, 30);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(tickSeconds));
        logger.LogInformation("PulseTrack standalone worker '{NodeName}' started (MaxConcurrency={Max}).", nodeName, maxConcurrency);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var listScope = scopeFactory.CreateScope();
                var repo = listScope.ServiceProvider.GetRequiredService<IMonitoredEndpointRepository>();
                var endpoints = await repo.GetAllAsync(onlyEnabled: true, stoppingToken);
                var now = DateTime.UtcNow;

                var dueIds = endpoints.Where(e => e.IsDueForProbe(now)).Select(e => e.Id).ToList();
                if (dueIds.Count == 0)
                {
                    continue;
                }

                await Parallel.ForEachAsync(
                    dueIds,
                    new ParallelOptions { MaxDegreeOfParallelism = maxConcurrency, CancellationToken = stoppingToken },
                    async (endpointId, ct) =>
                    {
                        using var scope = scopeFactory.CreateScope();
                        var scopedRepo = scope.ServiceProvider.GetRequiredService<IMonitoredEndpointRepository>();
                        var orchestrator = scope.ServiceProvider.GetRequiredService<ITelemetryOrchestratorService>();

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
                logger.LogWarning(ex, "Distributed worker tick encountered an error.");
            }
        }
    }
}
