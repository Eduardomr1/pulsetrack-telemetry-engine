using PulseTrack.Domain.Enums;
using PulseTrack.Domain.Exceptions;

namespace PulseTrack.Domain.Entities;

public sealed record HealthTransitionOutcome(
    HealthState PreviousState,
    HealthState NewState,
    bool ShouldOpenIncident,
    bool ShouldResolveActiveIncident,
    IncidentSeverity? SuggestedSeverity);

public sealed class MonitoredEndpoint
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public ProbeProtocol Protocol { get; private set; }
    public string Target { get; private set; } = string.Empty;
    public int? Port { get; private set; }
    public int? ExpectedStatusCode { get; private set; }
    public int TimeoutMs { get; private set; } = 5000;
    public int IntervalSeconds { get; private set; } = 15;
    public int DegradedThresholdMs { get; private set; } = 400;
    public int ConsecutiveFailureThreshold { get; private set; } = 3;
    public string EnvironmentTag { get; private set; } = "Production";
    public string RegionTag { get; private set; } = "us-west-2";
    public bool IsEnabled { get; private set; } = true;
    public HealthState CurrentHealthState { get; private set; } = HealthState.Unknown;
    public int ConsecutiveFailures { get; private set; }
    public DateTime? LastProbedAtUtc { get; private set; }
    public double? LastLatencyMs { get; private set; }
    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;
    public DateTime? UpdatedAtUtc { get; private set; }

    private MonitoredEndpoint() { }

    public MonitoredEndpoint(
        string code,
        string name,
        ProbeProtocol protocol,
        string target,
        int? port,
        int? expectedStatusCode,
        int timeoutMs,
        int intervalSeconds,
        int degradedThresholdMs,
        int consecutiveFailureThreshold,
        string environmentTag,
        string regionTag,
        Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new BusinessRuleValidationException("endpoint.invalid_code", "Endpoint code is required.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new BusinessRuleValidationException("endpoint.invalid_name", "Endpoint name is required.");
        }

        ValidateProtocolTarget(protocol, target, port);

        if (id.HasValue)
        {
            Id = id.Value;
        }

        Code = code.Trim().ToUpperInvariant();
        Name = name.Trim();
        Protocol = protocol;
        Target = target.Trim();
        Port = protocol == ProbeProtocol.Tcp ? port : null;
        ExpectedStatusCode = protocol == ProbeProtocol.Tcp ? null : expectedStatusCode ?? 200;
        TimeoutMs = Math.Clamp(timeoutMs, 200, 60_000);
        IntervalSeconds = Math.Clamp(intervalSeconds, 5, 3600);
        DegradedThresholdMs = Math.Max(10, degradedThresholdMs);
        ConsecutiveFailureThreshold = Math.Clamp(consecutiveFailureThreshold, 1, 20);
        EnvironmentTag = string.IsNullOrWhiteSpace(environmentTag) ? "Production" : environmentTag.Trim();
        RegionTag = string.IsNullOrWhiteSpace(regionTag) ? "us-west-2" : regionTag.Trim();
        IsEnabled = true;
    }

    public void UpdateConfiguration(
        string name,
        string target,
        int? port,
        int? expectedStatusCode,
        int timeoutMs,
        int intervalSeconds,
        int degradedThresholdMs,
        int consecutiveFailureThreshold,
        string environmentTag,
        string regionTag,
        bool isEnabled)
    {
        ValidateProtocolTarget(Protocol, target, port);

        Name = name.Trim();
        Target = target.Trim();
        Port = Protocol == ProbeProtocol.Tcp ? port : null;
        ExpectedStatusCode = Protocol == ProbeProtocol.Tcp ? null : expectedStatusCode ?? 200;
        TimeoutMs = Math.Clamp(timeoutMs, 200, 60_000);
        IntervalSeconds = Math.Clamp(intervalSeconds, 5, 3600);
        DegradedThresholdMs = Math.Max(10, degradedThresholdMs);
        ConsecutiveFailureThreshold = Math.Clamp(consecutiveFailureThreshold, 1, 20);
        EnvironmentTag = environmentTag.Trim();
        RegionTag = regionTag.Trim();
        IsEnabled = isEnabled;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public bool IsDueForProbe(DateTime utcNow) =>
        IsEnabled && (!LastProbedAtUtc.HasValue || (utcNow - LastProbedAtUtc.Value).TotalSeconds >= IntervalSeconds);

    public HealthTransitionOutcome RecordProbeOutcome(bool isSuccess, double totalLatencyMs, DateTime recordedAtUtc)
    {
        var previous = CurrentHealthState;
        LastProbedAtUtc = recordedAtUtc;
        LastLatencyMs = Math.Round(totalLatencyMs, 2);
        UpdatedAtUtc = recordedAtUtc;

        if (!isSuccess)
        {
            ConsecutiveFailures++;
            if (ConsecutiveFailures >= ConsecutiveFailureThreshold)
            {
                CurrentHealthState = HealthState.Down;
                return new HealthTransitionOutcome(
                    previous,
                    CurrentHealthState,
                    ShouldOpenIncident: previous != HealthState.Down,
                    ShouldResolveActiveIncident: false,
                    SuggestedSeverity: IncidentSeverity.Critical);
            }

            CurrentHealthState = HealthState.Degraded;
            return new HealthTransitionOutcome(
                previous,
                CurrentHealthState,
                ShouldOpenIncident: false,
                ShouldResolveActiveIncident: false,
                SuggestedSeverity: null);
        }

        ConsecutiveFailures = 0;
        if (totalLatencyMs >= DegradedThresholdMs)
        {
            CurrentHealthState = HealthState.Degraded;
            return new HealthTransitionOutcome(
                previous,
                CurrentHealthState,
                ShouldOpenIncident: previous == HealthState.Healthy || previous == HealthState.Unknown,
                ShouldResolveActiveIncident: false,
                SuggestedSeverity: IncidentSeverity.Warning);
        }

        CurrentHealthState = HealthState.Healthy;
        return new HealthTransitionOutcome(
            previous,
            CurrentHealthState,
            ShouldOpenIncident: false,
            ShouldResolveActiveIncident: previous is HealthState.Down or HealthState.Degraded,
            SuggestedSeverity: null);
    }

    private static void ValidateProtocolTarget(ProbeProtocol protocol, string target, int? port)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new BusinessRuleValidationException("endpoint.invalid_target", "Endpoint target host or URL is required.");
        }

        if (protocol == ProbeProtocol.Tcp)
        {
            if (port is null or < 1 or > 65535)
            {
                throw new BusinessRuleValidationException("endpoint.invalid_tcp_port", "TCP endpoints require a valid port between 1 and 65535.");
            }
        }
        else
        {
            if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new BusinessRuleValidationException("endpoint.invalid_http_url", "HTTP/HTTPS endpoints require an absolute http:// or https:// URL.");
            }
        }
    }
}

public sealed class ProbeSample
{
    public long Id { get; private set; }
    public Guid EndpointId { get; private set; }
    public DateTime RecordedAtUtc { get; private set; }
    public ProbeProtocol Protocol { get; private set; }
    public bool IsSuccess { get; private set; }
    public int? StatusCode { get; private set; }
    public double DnsLookupMs { get; private set; }
    public double TcpConnectMs { get; private set; }
    public double TtfbMs { get; private set; }
    public double TotalLatencyMs { get; private set; }
    public int ResponseBytes { get; private set; }
    public ProbeErrorCategory ErrorCategory { get; private set; }
    public string? ErrorMessage { get; private set; }
    public string WorkerNode { get; private set; } = "worker-01";

    private ProbeSample() { }

    public ProbeSample(
        Guid endpointId,
        DateTime recordedAtUtc,
        ProbeProtocol protocol,
        bool isSuccess,
        int? statusCode,
        double dnsLookupMs,
        double tcpConnectMs,
        double ttfbMs,
        double totalLatencyMs,
        int responseBytes,
        ProbeErrorCategory errorCategory,
        string? errorMessage,
        string workerNode)
    {
        EndpointId = endpointId;
        RecordedAtUtc = DateTime.SpecifyKind(recordedAtUtc, DateTimeKind.Utc);
        Protocol = protocol;
        IsSuccess = isSuccess;
        StatusCode = statusCode;
        DnsLookupMs = Math.Round(Math.Max(0, dnsLookupMs), 2);
        TcpConnectMs = Math.Round(Math.Max(0, tcpConnectMs), 2);
        TtfbMs = Math.Round(Math.Max(0, ttfbMs), 2);
        TotalLatencyMs = Math.Round(Math.Max(0, totalLatencyMs), 2);
        ResponseBytes = Math.Max(0, responseBytes);
        ErrorCategory = errorCategory;
        ErrorMessage = errorMessage?.Length > 480 ? errorMessage[..480] : errorMessage;
        WorkerNode = string.IsNullOrWhiteSpace(workerNode) ? Environment.MachineName : workerNode.Trim();
    }
}

public sealed class TelemetryIncident
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EndpointId { get; private set; }
    public MonitoredEndpoint? Endpoint { get; private set; }
    public IncidentSeverity Severity { get; private set; }
    public IncidentStatus Status { get; private set; } = IncidentStatus.Open;
    public string Title { get; private set; } = string.Empty;
    public string RootCauseSummary { get; private set; } = string.Empty;
    public int TriggeredByFailureCount { get; private set; }
    public double? PeakLatencyMs { get; private set; }
    public DateTime OpenedAtUtc { get; private set; } = DateTime.UtcNow;
    public DateTime? AcknowledgedAtUtc { get; private set; }
    public string? AcknowledgedBy { get; private set; }
    public DateTime? ResolvedAtUtc { get; private set; }

    private TelemetryIncident() { }

    public TelemetryIncident(
        Guid endpointId,
        IncidentSeverity severity,
        string title,
        string rootCauseSummary,
        int triggeredByFailureCount,
        double? peakLatencyMs,
        DateTime? openedAtUtc = null)
    {
        EndpointId = endpointId;
        Severity = severity;
        Status = IncidentStatus.Open;
        Title = title.Trim();
        RootCauseSummary = rootCauseSummary.Trim();
        TriggeredByFailureCount = Math.Max(1, triggeredByFailureCount);
        PeakLatencyMs = peakLatencyMs.HasValue ? Math.Round(peakLatencyMs.Value, 2) : null;
        OpenedAtUtc = openedAtUtc ?? DateTime.UtcNow;
    }

    public void Acknowledge(string acknowledgedBy, DateTime? utcNow = null)
    {
        if (Status == IncidentStatus.Resolved)
        {
            throw new ConflictException("incident.already_resolved", "Resolved incidents cannot be acknowledged.");
        }

        if (string.IsNullOrWhiteSpace(acknowledgedBy))
        {
            throw new BusinessRuleValidationException("incident.invalid_operator", "Operator name is required to acknowledge an incident.");
        }

        Status = IncidentStatus.Acknowledged;
        AcknowledgedBy = acknowledgedBy.Trim();
        AcknowledgedAtUtc = utcNow ?? DateTime.UtcNow;
    }

    public void Resolve(string? resolutionNote = null, DateTime? utcNow = null)
    {
        if (Status == IncidentStatus.Resolved)
        {
            return;
        }

        Status = IncidentStatus.Resolved;
        ResolvedAtUtc = utcNow ?? DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(resolutionNote))
        {
            RootCauseSummary = $"{RootCauseSummary} | Resolution: {resolutionNote.Trim()}";
        }
    }
}
