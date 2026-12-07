using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace PulseTrack.Api.Observability;

public sealed class PulseTrackMetrics : IDisposable
{
    public const string MeterName = "PulseTrack.Telemetry";

    private readonly Meter _meter;
    private readonly Counter<long> _apiRequestsTotal;
    private readonly Counter<long> _anomaliesEvaluatedTotal;
    private readonly Counter<long> _csvExportsTotal;

    public PulseTrackMetrics()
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

    public void Dispose() => _meter.Dispose();
}
