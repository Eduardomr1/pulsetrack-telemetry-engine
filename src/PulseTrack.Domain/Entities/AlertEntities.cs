using PulseTrack.Domain.Enums;
using PulseTrack.Domain.Exceptions;

namespace PulseTrack.Domain.Entities;

public static class AlertEventTypes
{
    public const string IncidentOpened = "incident.opened";
    public const string IncidentResolved = "incident.resolved";
    public const string AlertTest = "alert.test";
}

public sealed class AlertChannel
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Name { get; private set; } = string.Empty;
    public AlertChannelType ChannelType { get; private set; }
    public string TargetUrl { get; private set; } = string.Empty;
    public string SigningSecret { get; private set; } = string.Empty;
    public IncidentSeverity MinSeverity { get; private set; } = IncidentSeverity.Warning;
    public int CooldownMinutes { get; private set; } = 5;
    public bool IsEnabled { get; private set; } = true;
    public DateTime? LastNotifiedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;

    private AlertChannel() { }

    public AlertChannel(
        string name,
        AlertChannelType channelType,
        string targetUrl,
        string signingSecret,
        IncidentSeverity minSeverity = IncidentSeverity.Warning,
        int cooldownMinutes = 5,
        bool isEnabled = true,
        Guid? id = null,
        DateTime? createdAtUtc = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new BusinessRuleValidationException("alert.invalid_name", "Alert channel name is required.");
        }

        if (!Uri.TryCreate(targetUrl?.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new BusinessRuleValidationException("alert.invalid_target_url", "Alert channel target URL must be an absolute http:// or https:// URL.");
        }

        if (string.IsNullOrWhiteSpace(signingSecret) || signingSecret.Trim().Length < 8)
        {
            throw new BusinessRuleValidationException("alert.invalid_signing_secret", "Alert channel signing secret must be at least 8 characters long.");
        }

        if (id.HasValue)
        {
            Id = id.Value;
        }

        Name = name.Trim();
        ChannelType = channelType;
        TargetUrl = targetUrl.Trim();
        SigningSecret = signingSecret.Trim();
        MinSeverity = minSeverity;
        CooldownMinutes = Math.Clamp(cooldownMinutes, 0, 1440);
        IsEnabled = isEnabled;
        CreatedAtUtc = DateTime.SpecifyKind(createdAtUtc ?? DateTime.UtcNow, DateTimeKind.Utc);
    }

    public bool CanNotify(IncidentSeverity severity, DateTime utcNow)
    {
        if (!IsEnabled)
        {
            return false;
        }

        if (severity < MinSeverity)
        {
            return false;
        }

        if (CooldownMinutes > 0 && LastNotifiedAtUtc.HasValue)
        {
            var normalizedNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
            var elapsed = normalizedNow - LastNotifiedAtUtc.Value;
            if (elapsed < TimeSpan.FromMinutes(CooldownMinutes))
            {
                return false;
            }
        }

        return true;
    }

    public bool CanNotifyResolution(IncidentSeverity severity) =>
        IsEnabled && severity >= MinSeverity;

    public void MarkNotified(DateTime utcNow)
    {
        LastNotifiedAtUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
    }

    public void SetEnabled(bool isEnabled)
    {
        IsEnabled = isEnabled;
    }
}

public sealed class AlertDispatchLog
{
    public long Id { get; private set; }
    public Guid AlertChannelId { get; private set; }
    public AlertChannel? AlertChannel { get; private set; }
    public Guid? IncidentId { get; private set; }
    public string EventType { get; private set; } = AlertEventTypes.IncidentOpened;
    public string PayloadJson { get; private set; } = string.Empty;
    public string SignatureHeader { get; private set; } = string.Empty;
    public int? HttpStatusCode { get; private set; }
    public bool Succeeded { get; private set; }
    public double DurationMs { get; private set; }
    public DateTime DispatchedAtUtc { get; private set; } = DateTime.UtcNow;

    private AlertDispatchLog() { }

    public AlertDispatchLog(
        Guid alertChannelId,
        Guid? incidentId,
        string eventType,
        string payloadJson,
        string signatureHeader,
        int? httpStatusCode,
        bool succeeded,
        double durationMs,
        DateTime? dispatchedAtUtc = null)
    {
        if (alertChannelId == Guid.Empty)
        {
            throw new BusinessRuleValidationException("alert.invalid_channel_id", "AlertChannelId is required.");
        }

        AlertChannelId = alertChannelId;
        IncidentId = incidentId;
        EventType = string.IsNullOrWhiteSpace(eventType) ? AlertEventTypes.IncidentOpened : eventType.Trim();
        PayloadJson = payloadJson ?? string.Empty;
        SignatureHeader = signatureHeader ?? string.Empty;
        HttpStatusCode = httpStatusCode;
        Succeeded = succeeded;
        DurationMs = Math.Round(Math.Max(0, durationMs), 2);
        DispatchedAtUtc = DateTime.SpecifyKind(dispatchedAtUtc ?? DateTime.UtcNow, DateTimeKind.Utc);
    }
}
