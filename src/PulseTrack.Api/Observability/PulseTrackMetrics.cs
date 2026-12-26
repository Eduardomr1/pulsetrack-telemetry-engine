using System.Diagnostics;
using System.Diagnostics.Metrics;
using PulseTrack.Application.Abstractions;

namespace PulseTrack.Api.Observability;

public sealed class PulseTrackMetrics : IDisposable
{
    public const string MeterName = "PulseTrack.Telemetry";

    private readonly Meter _meter;
    private readonly Counter<long> _apiRequestsTotal;
    private readonly Counter<long> _anomaliesEvaluatedTotal;
    private readonly Counter<long> _csvExportsTotal;
    private readonly Histogram<double> _batchFlushDurationMs;
    private readonly Counter<long> _batchFlushFailuresTotal;

    public PulseTrackMetrics(ITelemetryIngestionChannel ingestionChannel)
    {
        _meter = new Meter(MeterName, "2.0.0");

        _apiRequestsTotal = _meter.CreateCounter<long>(
            name: "pulsetrack_api_requests_total",
            unit: "{request}",
            description: "Total number of PulseTrack REST API requests handled.");

        _anomaliesEvaluatedTotal = _meter.CreateCounter<long>(
            name: "pulsetrack_anomalies_evaluated_total",
            unit: "{evaluation}",
            description: "Total number of sliding-window latency anomaly evaluations executed.");

        _csvExportsTotal = _meter.CreateCounter<long>(
            name: "pulsetrack_csv_exports_total",
            unit: "{export}",
            description: "Total number of CSV telemetry and incident audit exports generated.");

        _batchFlushDurationMs = _meter.CreateHistogram<double>(
            name: "pulsetrack_batch_flush_duration_ms",
            description: "Duration in milliseconds to persist a coalesced ingestion batch.");

        _batchFlushFailuresTotal = _meter.CreateCounter<long>(
            name: "pulsetrack_batch_flush_failures_total",
            unit: "{failure}",
            description: "Total number of failed telemetry batch persistence attempts.");

        _meter.CreateObservableGauge(
            name: "pulsetrack_channel_depth",
            observeValue: () => ingestionChannel.GetStats().CurrentQueueDepth,
            unit: "{sample}",
            description: "Current number of probe samples buffered in the bounded ingestion channel.");

        _meter.CreateObservableCounter(
            name: "pulsetrack_channel_dropped_total",
            observeValue: () => ingestionChannel.GetStats().DroppedCount,
            unit: "{sample}",
            description: "Total number of oldest probe samples dropped under ingestion channel backpressure.");

        _meter.CreateObservableCounter(
            name: "pulsetrack_channel_flushed_samples_total",
            observeValue: () => ingestionChannel.GetStats().TotalFlushed,
            unit: "{sample}",
            description: "Total number of probe samples flushed to durable storage.");
    }

    public void RecordApiRequest(string method, string routeGroup, int statusCode)
    {
        var tags = new TagList
        {
            { "method", method },
            { "route_group", routeGroup },
            { "status_code", statusCode }
        };
        _apiRequestsTotal.Add(1, tags);
    }

    public void RecordAnomaliesEvaluated(int evaluatedEndpoints, int criticalCount, int warningCount)
    {
        var tags = new TagList
        {
            { "critical_detected", criticalCount > 0 },
            { "warning_detected", warningCount > 0 }
        };
        _anomaliesEvaluatedTotal.Add(Math.Max(1, evaluatedEndpoints), tags);
    }

    public void RecordCsvExport(string exportType)
    {
        var tags = new TagList
        {
            { "export_type", exportType }
        };
        _csvExportsTotal.Add(1, tags);
    }

    public void RecordBatchFlush(int batchSize, double durationMs, bool succeeded)
    {
        var tags = new TagList
        {
            { "outcome", succeeded ? "success" : "failure" }
        };
        _batchFlushDurationMs.Record(Math.Max(0, durationMs), tags);

        if (!succeeded)
        {
            _batchFlushFailuresTotal.Add(1, new TagList { { "batch_size", Math.Max(0, batchSize) } });
        }
    }

    public void Dispose() => _meter.Dispose();
}
