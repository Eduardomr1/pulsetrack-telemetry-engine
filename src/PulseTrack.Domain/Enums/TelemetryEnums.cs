namespace PulseTrack.Domain.Enums;

public enum ProbeProtocol
{
    Http = 0,
    Https = 1,
    Tcp = 2
}

public enum HealthState
{
    Unknown = 0,
    Healthy = 1,
    Degraded = 2,
    Down = 3
}

public enum ProbeErrorCategory
{
    None = 0,
    DnsResolutionFailed = 1,
    TcpConnectionRefused = 2,
    Timeout = 3,
    TlsHandshakeFailed = 4,
    HttpStatusMismatch = 5,
    NetworkUnreachable = 6,
    UnexpectedError = 7
}

public enum IncidentSeverity
{
    Warning = 0,
    Critical = 1
}

public enum IncidentStatus
{
    Open = 0,
    Acknowledged = 1,
    Resolved = 2
}

public enum AlertChannelType
{
    Slack = 0,
    Discord = 1,
    GenericWebhook = 2
}

public enum SloComplianceState
{
    Compliant = 0,
    Burning = 1,
    Breached = 2
}

public enum BurnRateAlertLevel
{
    None = 0,
    SlowBurn = 1,
    FastBurn = 2
}

