using System.Text;
using FluentAssertions;
using PulseTrack.Application.DTOs;
using PulseTrack.Infrastructure.Reporting;
using Xunit;

namespace PulseTrack.UnitTests;

public sealed class TelemetryCsvExporterTests
{
    [Fact]
    public void ExportEndpointMetricsCsv_IncludesUtf8BomAndEscapesQuotedNames()
    {
        var exporter = new CsvTelemetryReportExporter();
        var item = new EndpointPercentileMetricsDto(
            Guid.NewGuid(),
            "API-CORE-01",
            "Core, \"Edge\" Gateway",
            "Https",
            "Production",
            "Healthy",
            120,
            119,
            99.17,
            42.5,
            5.1,
            39.0,
            88.4,
            112.9,
            145.0,
            0.975);

        var bytes = exporter.ExportEndpointMetricsCsv([item]);
        var csv = Encoding.UTF8.GetString(bytes.Skip(3).ToArray());

        bytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble());
        csv.Should().Contain("Code,Name,Protocol,EnvironmentTag,HealthState");
        csv.Should().Contain("\"Core, \"\"Edge\"\" Gateway\"");
        csv.Should().Contain("0.975");
    }

    [Fact]
    public void ExportIncidentsCsv_SerializesRootCauseAndTimestamps()
    {
        var exporter = new CsvTelemetryReportExporter();
        var inc = new IncidentDto(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "TCP-SQL-01",
            "Primary SQL Socket",
            "Critical",
            "Resolved",
            "Socket Refused, \"Port 1433\"",
            "Connection refused during failover",
            3,
            310.5,
            new DateTime(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 3, 10, 2, 0, DateTimeKind.Utc),
            "SRE Lead",
            new DateTime(2026, 12, 3, 10, 8, 0, DateTimeKind.Utc));

        var bytes = exporter.ExportIncidentsCsv([inc]);
        var csv = Encoding.UTF8.GetString(bytes.Skip(3).ToArray());

        csv.Should().Contain("\"Socket Refused, \"\"Port 1433\"\"\"");
        csv.Should().Contain("SRE Lead");
    }
}
