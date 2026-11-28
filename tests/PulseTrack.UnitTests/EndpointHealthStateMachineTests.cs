using FluentAssertions;
using PulseTrack.Domain.Entities;
using PulseTrack.Domain.Enums;
using PulseTrack.Domain.Exceptions;
using Xunit;

namespace PulseTrack.UnitTests;

public sealed class EndpointHealthStateMachineTests
{
    private static MonitoredEndpoint CreateHttpEndpoint(int failThreshold = 2, int degradedMs = 300) =>
        new("API-TEST-01", "Checkout API", ProbeProtocol.Http, "http://localhost:5150/api/v1/diagnostics/ping",
            null, 200, 3000, 15, degradedMs, failThreshold, "Production", "us-west-2");

    [Fact]
    public void RecordProbeOutcome_ConsecutiveFailuresReachThreshold_MarksDownOpensIncidentAndAutoResolvesOnRecovery()
    {
        var ep = CreateHttpEndpoint(failThreshold: 2);
        var now = DateTime.UtcNow;

        var firstFail = ep.RecordProbeOutcome(false, 3000, now);
        firstFail.NewState.Should().Be(HealthState.Degraded);
        firstFail.ShouldOpenIncident.Should().BeFalse();
        ep.ConsecutiveFailures.Should().Be(1);

        var secondFail = ep.RecordProbeOutcome(false, 3000, now.AddSeconds(15));
        secondFail.NewState.Should().Be(HealthState.Down);
        secondFail.ShouldOpenIncident.Should().BeTrue();
        secondFail.SuggestedSeverity.Should().Be(IncidentSeverity.Critical);
        ep.ConsecutiveFailures.Should().Be(2);

        var recovery = ep.RecordProbeOutcome(true, 45.2, now.AddSeconds(30));
        recovery.NewState.Should().Be(HealthState.Healthy);
        recovery.ShouldResolveActiveIncident.Should().BeTrue();
        ep.ConsecutiveFailures.Should().Be(0);
    }

    [Fact]
    public void RecordProbeOutcome_ExceedingSlaLatencyThreshold_MarksDegradedAndOpensWarningIncident()
    {
        var ep = CreateHttpEndpoint(degradedMs: 250);
        var now = DateTime.UtcNow;

        ep.RecordProbeOutcome(true, 80, now).NewState.Should().Be(HealthState.Healthy);

        var slow = ep.RecordProbeOutcome(true, 420, now.AddSeconds(15));
        slow.NewState.Should().Be(HealthState.Degraded);
        slow.ShouldOpenIncident.Should().BeTrue();
        slow.SuggestedSeverity.Should().Be(IncidentSeverity.Warning);
    }

    [Fact]
    public void MonitoredEndpoint_TcpWithoutValidPort_ThrowsBusinessRuleValidationException()
    {
        var act = () => new MonitoredEndpoint("TCP-BAD", "Invalid TCP", ProbeProtocol.Tcp, "127.0.0.1",
            port: null, expectedStatusCode: null, 2000, 15, 100, 3, "Prod", "us-west-2");

        act.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "endpoint.invalid_tcp_port");
    }
}
