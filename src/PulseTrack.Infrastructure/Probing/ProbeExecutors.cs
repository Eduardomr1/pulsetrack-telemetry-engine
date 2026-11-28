using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using PulseTrack.Application.Abstractions;
using PulseTrack.Domain.Entities;
using PulseTrack.Domain.Enums;

namespace PulseTrack.Infrastructure.Probing;

internal sealed class ProbeTimingContext
{
    public double DnsLookupMs { get; set; }
    public double TcpConnectMs { get; set; }
}

internal static class ProbeTimingScope
{
    public static readonly AsyncLocal<ProbeTimingContext?> Current = new();
}

public sealed class TcpSocketProbeExecutor : IProbeExecutor
{
    public async Task<ProbeSample> ExecuteProbeAsync(MonitoredEndpoint endpoint, string workerNode, CancellationToken cancellationToken = default)
    {
        var recordedAtUtc = DateTime.UtcNow;
        var port = endpoint.Port ?? 80;
        var totalSw = Stopwatch.StartNew();
        double dnsMs = 0;
        double tcpMs = 0;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(endpoint.TimeoutMs));

        try
        {
            var dnsSw = Stopwatch.StartNew();
            IPAddress[] addresses;
            if (IPAddress.TryParse(endpoint.Target, out var parsedIp))
            {
                addresses = [parsedIp];
            }
            else
            {
                addresses = await Dns.GetHostAddressesAsync(endpoint.Target, timeoutCts.Token);
            }
            dnsSw.Stop();
            dnsMs = dnsSw.Elapsed.TotalMilliseconds;

            if (addresses.Length == 0)
            {
                totalSw.Stop();
                return new ProbeSample(endpoint.Id, recordedAtUtc, ProbeProtocol.Tcp, false, null, dnsMs, 0, 0, totalSw.Elapsed.TotalMilliseconds, 0, ProbeErrorCategory.DnsResolutionFailed, "DNS resolved zero addresses.", workerNode);
            }

            using var tcpClient = new TcpClient(addresses[0].AddressFamily);
            tcpClient.NoDelay = true;

            var tcpSw = Stopwatch.StartNew();
            await tcpClient.ConnectAsync(addresses[0], port, timeoutCts.Token);
            tcpSw.Stop();
            tcpMs = tcpSw.Elapsed.TotalMilliseconds;
            totalSw.Stop();

            return new ProbeSample(
                endpoint.Id,
                recordedAtUtc,
                ProbeProtocol.Tcp,
                isSuccess: true,
                statusCode: null,
                dnsLookupMs: dnsMs,
                tcpConnectMs: tcpMs,
                ttfbMs: 0,
                totalLatencyMs: totalSw.Elapsed.TotalMilliseconds,
                responseBytes: 0,
                errorCategory: ProbeErrorCategory.None,
                errorMessage: null,
                workerNode: workerNode);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            totalSw.Stop();
            return new ProbeSample(endpoint.Id, recordedAtUtc, ProbeProtocol.Tcp, false, null, dnsMs, tcpMs, 0, totalSw.Elapsed.TotalMilliseconds, 0, ProbeErrorCategory.Timeout, $"TCP connect timed out after {endpoint.TimeoutMs} ms.", workerNode);
        }
        catch (SocketException sockEx)
        {
            totalSw.Stop();
            var category = sockEx.SocketErrorCode switch
            {
                SocketError.HostNotFound or SocketError.TryAgain => ProbeErrorCategory.DnsResolutionFailed,
                SocketError.ConnectionRefused => ProbeErrorCategory.TcpConnectionRefused,
                SocketError.TimedOut => ProbeErrorCategory.Timeout,
                SocketError.NetworkUnreachable or SocketError.HostUnreachable => ProbeErrorCategory.NetworkUnreachable,
                _ => ProbeErrorCategory.UnexpectedError
            };

            return new ProbeSample(endpoint.Id, recordedAtUtc, ProbeProtocol.Tcp, false, null, dnsMs, tcpMs, 0, totalSw.Elapsed.TotalMilliseconds, 0, category, $"TCP socket error ({sockEx.SocketErrorCode}): {sockEx.Message}", workerNode);
        }
        catch (Exception ex)
        {
            totalSw.Stop();
            return new ProbeSample(endpoint.Id, recordedAtUtc, ProbeProtocol.Tcp, false, null, dnsMs, tcpMs, 0, totalSw.Elapsed.TotalMilliseconds, 0, ProbeErrorCategory.UnexpectedError, ex.Message, workerNode);
        }
    }
}

public sealed class HttpEndpointProbeExecutor(IHttpClientFactory httpClientFactory) : IProbeExecutor
{
    public const string HttpClientName = "PulseTrackHttpProber";

    public static SocketsHttpHandler CreateInstrumentedHandler() =>
        new()
        {
            PooledConnectionLifetime = TimeSpan.Zero, // Measure real TCP handshake on every health probe
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 3,
            ConnectCallback = async (context, ct) =>
            {
                var timing = ProbeTimingScope.Current.Value;
                var dnsSw = Stopwatch.StartNew();
                var addresses = IPAddress.TryParse(context.DnsEndPoint.Host, out var ip)
                    ? [ip]
                    : await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
                dnsSw.Stop();

                if (timing is not null)
                {
                    timing.DnsLookupMs = dnsSw.Elapsed.TotalMilliseconds;
                }

                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    var tcpSw = Stopwatch.StartNew();
                    await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, ct);
                    tcpSw.Stop();
                    if (timing is not null)
                    {
                        timing.TcpConnectMs = tcpSw.Elapsed.TotalMilliseconds;
                    }

                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };

    public async Task<ProbeSample> ExecuteProbeAsync(MonitoredEndpoint endpoint, string workerNode, CancellationToken cancellationToken = default)
    {
        var recordedAtUtc = DateTime.UtcNow;
        var timing = new ProbeTimingContext();
        ProbeTimingScope.Current.Value = timing;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(endpoint.TimeoutMs));

        var totalSw = Stopwatch.StartNew();
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint.Target);
            request.Headers.UserAgent.ParseAdd("PulseTrack-Telemetry-Engine/2.0");

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
            var ttfbMs = totalSw.Elapsed.TotalMilliseconds;

            var bodyBytes = await response.Content.ReadAsByteArrayAsync(timeoutCts.Token);
            totalSw.Stop();

            var statusCode = (int)response.StatusCode;
            var expectedStatus = endpoint.ExpectedStatusCode;
            var matchedStatus = expectedStatus.HasValue ? statusCode == expectedStatus.Value : response.IsSuccessStatusCode;

            return new ProbeSample(
                endpoint.Id,
                recordedAtUtc,
                endpoint.Protocol,
                isSuccess: matchedStatus,
                statusCode: statusCode,
                dnsLookupMs: timing.DnsLookupMs,
                tcpConnectMs: timing.TcpConnectMs,
                ttfbMs: ttfbMs,
                totalLatencyMs: totalSw.Elapsed.TotalMilliseconds,
                responseBytes: bodyBytes.Length,
                errorCategory: matchedStatus ? ProbeErrorCategory.None : ProbeErrorCategory.HttpStatusMismatch,
                errorMessage: matchedStatus ? null : $"Expected HTTP {expectedStatus?.ToString() ?? "2xx"} but received {statusCode}.",
                workerNode: workerNode);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            totalSw.Stop();
            return new ProbeSample(endpoint.Id, recordedAtUtc, endpoint.Protocol, false, null, timing.DnsLookupMs, timing.TcpConnectMs, 0, totalSw.Elapsed.TotalMilliseconds, 0, ProbeErrorCategory.Timeout, $"HTTP probe timed out after {endpoint.TimeoutMs} ms.", workerNode);
        }
        catch (HttpRequestException httpEx)
        {
            totalSw.Stop();
            var category = ClassifyHttpException(httpEx);
            return new ProbeSample(endpoint.Id, recordedAtUtc, endpoint.Protocol, false, (int?)httpEx.StatusCode, timing.DnsLookupMs, timing.TcpConnectMs, 0, totalSw.Elapsed.TotalMilliseconds, 0, category, httpEx.Message, workerNode);
        }
        catch (Exception ex)
        {
            totalSw.Stop();
            return new ProbeSample(endpoint.Id, recordedAtUtc, endpoint.Protocol, false, null, timing.DnsLookupMs, timing.TcpConnectMs, 0, totalSw.Elapsed.TotalMilliseconds, 0, ProbeErrorCategory.UnexpectedError, ex.Message, workerNode);
        }
        finally
        {
            ProbeTimingScope.Current.Value = null;
        }
    }

    private static ProbeErrorCategory ClassifyHttpException(HttpRequestException ex)
    {
        if (ex.InnerException is AuthenticationException)
        {
            return ProbeErrorCategory.TlsHandshakeFailed;
        }

        if (ex.InnerException is SocketException sock)
        {
            return sock.SocketErrorCode switch
            {
                SocketError.HostNotFound or SocketError.TryAgain => ProbeErrorCategory.DnsResolutionFailed,
                SocketError.ConnectionRefused => ProbeErrorCategory.TcpConnectionRefused,
                SocketError.TimedOut => ProbeErrorCategory.Timeout,
                _ => ProbeErrorCategory.NetworkUnreachable
            };
        }

        return ProbeErrorCategory.UnexpectedError;
    }
}

public sealed class CompositeProbeExecutor(
    TcpSocketProbeExecutor tcpExecutor,
    HttpEndpointProbeExecutor httpExecutor) : IProbeExecutor
{
    public Task<ProbeSample> ExecuteProbeAsync(MonitoredEndpoint endpoint, string workerNode, CancellationToken cancellationToken = default) =>
        endpoint.Protocol == ProbeProtocol.Tcp
            ? tcpExecutor.ExecuteProbeAsync(endpoint, workerNode, cancellationToken)
            : httpExecutor.ExecuteProbeAsync(endpoint, workerNode, cancellationToken);
}
