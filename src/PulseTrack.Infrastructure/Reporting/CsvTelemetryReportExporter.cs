using System.Globalization;
using System.Text;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;

namespace PulseTrack.Infrastructure.Reporting;

public sealed class CsvTelemetryReportExporter : ITelemetryReportExporter
{
    public byte[] ExportEndpointMetricsCsv(IEnumerable<EndpointPercentileMetricsDto> metrics)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Code,Name,Protocol,EnvironmentTag,HealthState,TotalSamples,SuccessCount,AvailabilityPct,AvgLatencyMs,AvgTcpConnectMs,P50LatencyMs,P95LatencyMs,P99LatencyMs,MaxLatencyMs,ApdexScore");

        foreach (var m in metrics)
        {
            sb.AppendJoin(',',
                Escape(m.Code),
                Escape(m.Name),
                Escape(m.Protocol),
                Escape(m.EnvironmentTag),
                Escape(m.CurrentHealthState),
                m.TotalSamples.ToString(CultureInfo.InvariantCulture),
                m.SuccessCount.ToString(CultureInfo.InvariantCulture),
                m.AvailabilityPct.ToString("F2", CultureInfo.InvariantCulture),
                m.AvgLatencyMs.ToString("F2", CultureInfo.InvariantCulture),
                m.AvgTcpConnectMs.ToString("F2", CultureInfo.InvariantCulture),
                m.P50LatencyMs.ToString("F2", CultureInfo.InvariantCulture),
                m.P95LatencyMs.ToString("F2", CultureInfo.InvariantCulture),
                m.P99LatencyMs.ToString("F2", CultureInfo.InvariantCulture),
                m.MaxLatencyMs.ToString("F2", CultureInfo.InvariantCulture),
                m.ApdexScore.ToString("F3", CultureInfo.InvariantCulture));
            sb.AppendLine();
        }

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    public byte[] ExportIncidentsCsv(IEnumerable<IncidentDto> incidents)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Id,EndpointCode,EndpointName,Severity,Status,Title,RootCauseSummary,TriggeredByFailureCount,PeakLatencyMs,OpenedAtUtc,AcknowledgedBy,AcknowledgedAtUtc,ResolvedAtUtc");

        foreach (var i in incidents)
        {
            sb.AppendJoin(',',
                i.Id.ToString("D"),
                Escape(i.EndpointCode),
                Escape(i.EndpointName),
                Escape(i.Severity),
                Escape(i.Status),
                Escape(i.Title),
                Escape(i.RootCauseSummary),
                i.TriggeredByFailureCount.ToString(CultureInfo.InvariantCulture),
                i.PeakLatencyMs?.ToString("F2", CultureInfo.InvariantCulture) ?? string.Empty,
                i.OpenedAtUtc.ToString("O", CultureInfo.InvariantCulture),
                Escape(i.AcknowledgedBy ?? string.Empty),
                i.AcknowledgedAtUtc?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
                i.ResolvedAtUtc?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty);
            sb.AppendLine();
        }

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    public static string Escape(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var needsQuotes = value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r');
        var escaped = value.Replace("\"", "\"\"");
        return needsQuotes ? $"\"{escaped}\"" : escaped;
    }
}
