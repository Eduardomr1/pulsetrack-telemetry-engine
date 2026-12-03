using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Entities;

namespace PulseTrack.Application.Abstractions;

public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

public interface IMonitoredEndpointRepository
{
    Task<IReadOnlyList<MonitoredEndpoint>> GetAllAsync(bool? onlyEnabled = null, CancellationToken cancellationToken = default);
    Task<MonitoredEndpoint?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<MonitoredEndpoint?> GetByCodeAsync(string code, CancellationToken cancellationToken = default);
    Task AddAsync(MonitoredEndpoint endpoint, CancellationToken cancellationToken = default);
    void Remove(MonitoredEndpoint endpoint);
}

public interface IIncidentRepository
{
    Task<IReadOnlyList<TelemetryIncident>> GetRecentAsync(string? status = null, Guid? endpointId = null, int limit = 50, CancellationToken cancellationToken = default);
    Task<TelemetryIncident?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TelemetryIncident?> GetActiveByEndpointIdAsync(Guid endpointId, CancellationToken cancellationToken = default);
    Task AddAsync(TelemetryIncident incident, CancellationToken cancellationToken = default);
}

public interface IProbeSampleStore
{
    Task<int> BulkInsertAsync(IReadOnlyList<ProbeSample> samples, CancellationToken cancellationToken = default);
}

public interface IProbeExecutor
{
    Task<ProbeSample> ExecuteProbeAsync(MonitoredEndpoint endpoint, string workerNode, CancellationToken cancellationToken = default);
}

public interface ITelemetryIngestionChannel
{
    bool TryEnqueue(ProbeSample sample);
    ValueTask EnqueueAsync(ProbeSample sample, CancellationToken cancellationToken = default);
    IAsyncEnumerable<IReadOnlyList<ProbeSample>> ReadBatchesAsync(int maxBatchSize, TimeSpan maxFlushDelay, CancellationToken cancellationToken);
    IngestionChannelStatsDto GetStats();
    void RecordBatchFlushed(int batchSize, double durationMs);
}

public interface ITelemetryBroadcaster
{
    Task BroadcastProbeSampleAsync(LiveProbeEventDto probeEvent, CancellationToken cancellationToken = default);
    Task BroadcastIncidentUpdateAsync(IncidentDto incident, CancellationToken cancellationToken = default);
    Task BroadcastBatchFlushAsync(BatchFlushEventDto batchEvent, CancellationToken cancellationToken = default);
}

public interface ITelemetryAnalyticsService
{
    Task<TelemetryOverviewDto> GetOverviewAsync(int windowMinutes = 60, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<EndpointPercentileMetricsDto>> GetEndpointMetricsAsync(int windowMinutes = 60, Guid? endpointId = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TimeSeriesPointDto>> GetLatencyTimeSeriesAsync(Guid? endpointId = null, int windowMinutes = 60, int bucketMinutes = 5, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LiveProbeEventDto>> GetRecentSamplesAsync(Guid? endpointId = null, int limit = 50, CancellationToken cancellationToken = default);
}

public interface ITelemetryReportExporter
{
    byte[] ExportEndpointMetricsCsv(IEnumerable<EndpointPercentileMetricsDto> metrics);
    byte[] ExportIncidentsCsv(IEnumerable<IncidentDto> incidents);
}
