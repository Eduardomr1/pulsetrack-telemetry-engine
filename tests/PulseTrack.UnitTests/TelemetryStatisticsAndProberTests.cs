using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using PulseTrack.Application.DTOs;
using PulseTrack.Application.Validators;
using PulseTrack.Domain.Entities;
using PulseTrack.Domain.Enums;
using PulseTrack.Infrastructure.Analytics;
using PulseTrack.Infrastructure.Ingestion;
using PulseTrack.Infrastructure.Probing;
using Xunit;

namespace PulseTrack.UnitTests;

public sealed class TelemetryStatisticsAndProberTests
{
    [Fact]
    public void Percentile_ComputesLinearInterpolationMatchingSqlPercentileCont()
    {
        double[] sorted = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100];

        TelemetryStatisticsCalculator.Percentile(sorted, 0.50).Should().Be(55.0);
        TelemetryStatisticsCalculator.Percentile(sorted, 0.95).Should().Be(95.5);
        TelemetryStatisticsCalculator.Percentile(sorted, 0.99).Should().Be(99.1);
        TelemetryStatisticsCalculator.Percentile([], 0.95).Should().Be(0);
    }

    [Fact]
    public void ComputeApdex_WeightsSatisfiedToleratingAndFrustratedSamplesCorrectly()
    {
        // T = 100ms: 2 satisfied (<=100), 1 tolerating (<=400), 1 frustrated (>400), 1 failed -> (2 + 0.5) / 5 = 0.5
        var samples = new[]
        {
            (true, 40.0),
            (true, 95.0),
            (true, 250.0),
            (true, 550.0),
            (false, 20.0)
        };

        TelemetryStatisticsCalculator.ComputeApdex(samples, 100.0).Should().Be(0.5);
    }

    [Fact]
    public async Task TelemetryIngestionChannel_BatchesConcurrentWritesCleanly()
    {
        var channel = new TelemetryIngestionChannel(capacity: 500);
        var endpointId = Guid.NewGuid();

        for (var i = 0; i < 12; i++)
        {
            channel.TryEnqueue(new ProbeSample(endpointId, DateTime.UtcNow, ProbeProtocol.Tcp, true, null, 0.2, 2.5, 0, 2.7, 0, ProbeErrorCategory.None, null, "unit-worker"))
                .Should().BeTrue();
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var batches = new List<IReadOnlyList<ProbeSample>>();

        await foreach (var batch in channel.ReadBatchesAsync(maxBatchSize: 5, maxFlushDelay: TimeSpan.FromMilliseconds(50), cts.Token))
        {
            batches.Add(batch);
            if (batches.Sum(b => b.Count) >= 12)
            {
                break;
            }
        }

        batches.Sum(b => b.Count).Should().Be(12);
        batches[0].Should().HaveCount(5);
        channel.GetStats().TotalEnqueued.Should().Be(12);
    }

    [Fact]
    public async Task TcpSocketProbeExecutor_MeasuresRealLoopbackHandshakeAndDetectsClosedPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var activePort = ((IPEndPoint)listener.LocalEndpoint).Port;

        var executor = new TcpSocketProbeExecutor();
        var endpoint = new MonitoredEndpoint("TCP-LIVE", "Loopback Listener", ProbeProtocol.Tcp, "127.0.0.1", activePort, null, 2000, 15, 200, 2, "Test", "local");

        var okSample = await executor.ExecuteProbeAsync(endpoint, "unit-node");
        okSample.IsSuccess.Should().BeTrue();
        okSample.ErrorCategory.Should().Be(ProbeErrorCategory.None);
        okSample.TotalLatencyMs.Should().BeGreaterThanOrEqualTo(0);

        listener.Stop();

        var failSample = await executor.ExecuteProbeAsync(endpoint, "unit-node");
        failSample.IsSuccess.Should().BeFalse();
        failSample.ErrorCategory.Should().BeOneOf(ProbeErrorCategory.TcpConnectionRefused, ProbeErrorCategory.Timeout);
    }

    [Fact]
    public void CreateEndpointValidator_RejectsInvalidHttpUrlAndInvalidCode()
    {
        var validator = new CreateEndpointRequestValidator();
        var invalid = new CreateEndpointRequest("bad code!", "X", ProbeProtocol.Https, "not-a-url", null, 999, 50, 1, 1, 0, "", "");

        var result = validator.Validate(invalid);
        result.IsValid.Should().BeFalse();
        result.Errors.Should().HaveCountGreaterThanOrEqualTo(4);
    }
}
