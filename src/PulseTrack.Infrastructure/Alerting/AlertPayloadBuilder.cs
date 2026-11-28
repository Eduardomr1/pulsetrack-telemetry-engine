using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Entities;
using PulseTrack.Domain.Enums;

namespace PulseTrack.Infrastructure.Alerting;

public static class AlertPayloadBuilder
{
    public const string SignatureHeaderName = "X-PulseTrack-Signature-256";
    public const string EventHeaderName = "X-PulseTrack-Event";
    public const string ChannelIdHeaderName = "X-PulseTrack-Channel-Id";
    public const string SignaturePrefix = "sha256=";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    public static string ComputeSignature(string payloadJson, string signingSecret)
    {
        ArgumentNullException.ThrowIfNull(payloadJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(signingSecret);

        var keyBytes = Encoding.UTF8.GetBytes(signingSecret);
        var payloadBytes = Encoding.UTF8.GetBytes(payloadJson);
        var hash = HMACSHA256.HashData(keyBytes, payloadBytes);
        return $"{SignaturePrefix}{Convert.ToHexStringLower(hash)}";
    }

    public static bool VerifySignature(string payloadJson, string signingSecret, string? signatureHeader)
    {
        if (string.IsNullOrWhiteSpace(signatureHeader) || string.IsNullOrWhiteSpace(signingSecret))
        {
            return false;
        }

        var expected = ComputeSignature(payloadJson, signingSecret);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var providedBytes = Encoding.UTF8.GetBytes(signatureHeader.Trim());

        return CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }

    public static string BuildIncidentPayloadJson(
        AlertChannelType channelType,
        string eventType,
        IncidentDto incident,
        DateTime? dispatchedAtUtc = null)
    {
        var timestampUtc = DateTime.SpecifyKind(dispatchedAtUtc ?? DateTime.UtcNow, DateTimeKind.Utc);

        return channelType switch
        {
            AlertChannelType.Slack => BuildSlackBlockKitPayload(eventType, incident, timestampUtc),
            AlertChannelType.Discord => BuildDiscordEmbedPayload(eventType, incident, timestampUtc),
            AlertChannelType.GenericWebhook => BuildGenericWebhookPayload(eventType, incident, timestampUtc),
            _ => BuildGenericWebhookPayload(eventType, incident, timestampUtc)
        };
    }

    public static string BuildTestPayloadJson(AlertChannel channel, DateTime? dispatchedAtUtc = null)
    {
        var timestampUtc = DateTime.SpecifyKind(dispatchedAtUtc ?? DateTime.UtcNow, DateTimeKind.Utc);
        var syntheticIncident = new IncidentDto(
            Guid.Empty,
            Guid.Empty,
            "SIM-TEST-01",
            "PulseTrack Alerting Verification Probe",
            channel.MinSeverity.ToString(),
            "Open",
            $"Test Alert Verification — {channel.Name}",
            $"Synthetic verification dispatch for {channel.ChannelType} channel '{channel.Name}' validating HMAC-SHA256 webhook delivery.",
            1,
            18.4,
            timestampUtc,
            null,
            null,
            null);

        return BuildIncidentPayloadJson(channel.ChannelType, AlertEventTypes.AlertTest, syntheticIncident, timestampUtc);
    }

    private static string BuildSlackBlockKitPayload(string eventType, IncidentDto incident, DateTime timestampUtc)
    {
        var badge = ResolveEventBadge(eventType, incident.Severity);
        var latencyText = incident.PeakLatencyMs.HasValue
            ? $"{incident.PeakLatencyMs.Value.ToString("F1", CultureInfo.InvariantCulture)} ms"
            : "N/A";

        var payload = new
        {
            text = $"{badge} {incident.Title} [{incident.EndpointCode}]",
            blocks = new object[]
            {
                new
                {
                    type = "header",
                    text = new
                    {
                        type = "plain_text",
                        text = $"{badge} {incident.Title}",
                        emoji = true
                    }
                },
                new
                {
                    type = "section",
                    fields = new object[]
                    {
                        new { type = "mrkdwn", text = $"*Event:*\n`{eventType}`" },
                        new { type = "mrkdwn", text = $"*Severity:*\n`{incident.Severity}`" },
                        new { type = "mrkdwn", text = $"*Endpoint:*\n`{incident.EndpointCode}` ({incident.EndpointName})" },
                        new { type = "mrkdwn", text = $"*Status:*\n`{incident.Status}`" },
                        new { type = "mrkdwn", text = $"*Peak Latency:*\n{latencyText}" },
                        new { type = "mrkdwn", text = $"*Failure Streak:*\n{incident.TriggeredByFailureCount}" }
                    }
                },
                new
                {
                    type = "section",
                    text = new
                    {
                        type = "mrkdwn",
                        text = $"*Root Cause Summary*\n{incident.RootCauseSummary}"
                    }
                },
                new
                {
                    type = "context",
                    elements = new object[]
                    {
                        new
                        {
                            type = "mrkdwn",
                            text = $"PulseTrack Telemetry Engine | Incident `{incident.Id}` | Dispatched `{timestampUtc:O}`"
                        }
                    }
                }
            }
        };

        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static string BuildDiscordEmbedPayload(string eventType, IncidentDto incident, DateTime timestampUtc)
    {
        var badge = ResolveEventBadge(eventType, incident.Severity);
        var color = ResolveDiscordEmbedColor(eventType, incident.Severity);
        var latencyText = incident.PeakLatencyMs.HasValue
            ? $"{incident.PeakLatencyMs.Value.ToString("F1", CultureInfo.InvariantCulture)} ms"
            : "N/A";

        var payload = new
        {
            username = "PulseTrack Telemetry",
            content = $"{badge} **{incident.Title}** (`{incident.EndpointCode}`)",
            embeds = new object[]
            {
                new
                {
                    title = incident.Title,
                    description = incident.RootCauseSummary,
                    color,
                    timestamp = timestampUtc.ToString("O", CultureInfo.InvariantCulture),
                    fields = new object[]
                    {
                        new { name = "Event", value = eventType, inline = true },
                        new { name = "Severity", value = incident.Severity, inline = true },
                        new { name = "Status", value = incident.Status, inline = true },
                        new { name = "Endpoint", value = $"{incident.EndpointCode} — {incident.EndpointName}", inline = false },
                        new { name = "Peak Latency", value = latencyText, inline = true },
                        new { name = "Failure Count", value = incident.TriggeredByFailureCount.ToString(CultureInfo.InvariantCulture), inline = true }
                    },
                    footer = new
                    {
                        text = $"PulseTrack Telemetry Engine • Incident {incident.Id}"
                    }
                }
            }
        };

        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static string BuildGenericWebhookPayload(string eventType, IncidentDto incident, DateTime timestampUtc)
    {
        var payload = new
        {
            schemaVersion = "1.0",
            source = "pulsetrack-telemetry-engine",
            eventType,
            dispatchedAtUtc = timestampUtc.ToString("O", CultureInfo.InvariantCulture),
            incident = new
            {
                id = incident.Id,
                endpointId = incident.EndpointId,
                endpointCode = incident.EndpointCode,
                endpointName = incident.EndpointName,
                severity = incident.Severity,
                status = incident.Status,
                title = incident.Title,
                rootCauseSummary = incident.RootCauseSummary,
                triggeredByFailureCount = incident.TriggeredByFailureCount,
                peakLatencyMs = incident.PeakLatencyMs,
                openedAtUtc = incident.OpenedAtUtc,
                resolvedAtUtc = incident.ResolvedAtUtc
            }
        };

        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static string ResolveEventBadge(string eventType, string severity) =>
        eventType switch
        {
            AlertEventTypes.IncidentResolved => "[RESOLVED]",
            AlertEventTypes.AlertTest => "[TEST ALERT]",
            _ when string.Equals(severity, nameof(IncidentSeverity.Critical), StringComparison.OrdinalIgnoreCase) => "[CRITICAL]",
            _ => "[WARNING]"
        };

    private static int ResolveDiscordEmbedColor(string eventType, string severity) =>
        eventType switch
        {
            AlertEventTypes.IncidentResolved => 0x10B981,
            AlertEventTypes.AlertTest => 0x38BDF8,
            _ when string.Equals(severity, nameof(IncidentSeverity.Critical), StringComparison.OrdinalIgnoreCase) => 0xF43F5E,
            _ => 0xF59E0B
        };
}
