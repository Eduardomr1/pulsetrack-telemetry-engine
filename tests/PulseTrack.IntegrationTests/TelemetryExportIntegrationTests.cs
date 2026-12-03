using System.Net;
using FluentAssertions;
using PulseTrack.IntegrationTests.TestInfrastructure;
using Xunit;

namespace PulseTrack.IntegrationTests;

public sealed class TelemetryExportIntegrationTests(PulseTrackWebAppFactory factory)
    : IClassFixture<PulseTrackWebAppFactory>
{
    [Fact]
    public async Task CsvExportEndpoints_ReturnValidUtf8CsvForMetricsAndIncidents()
    {
        var client = factory.CreateClient();

        var metricsResp = await client.GetAsync("/api/v1/telemetry/export/csv?windowMinutes=120");
        metricsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        metricsResp.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var metricsCsv = await metricsResp.Content.ReadAsStringAsync();
        metricsCsv.Should().Contain("Code,Name,Protocol,EnvironmentTag,HealthState");
        metricsCsv.Should().Contain("API-CORE-01");

        var incidentsResp = await client.GetAsync("/api/v1/incidents/export/csv");
        incidentsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        incidentsResp.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var incidentsCsv = await incidentsResp.Content.ReadAsStringAsync();
        incidentsCsv.Should().Contain("Id,EndpointCode,EndpointName,Severity,Status");
    }
}
