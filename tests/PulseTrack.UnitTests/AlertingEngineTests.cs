using System.Text.Json;
using FluentAssertions;
using PulseTrack.Application.DTOs;
using PulseTrack.Application.Validators;
using PulseTrack.Domain.Entities;
using PulseTrack.Domain.Enums;
using PulseTrack.Domain.Exceptions;
using PulseTrack.Infrastructure.Alerting;
using Xunit;

namespace PulseTrack.UnitTests;

public sealed class AlertingEngineTests
{
    private static IncidentDto CreateSampleIncident(string severity = "Critical", string status = "Open") =>
        new(
            Guid.Parse("D1000000-0000-0000-0000-000000000001"),
            Guid.Parse("A1000000-0000-0000-0000-000000000001"),
            "API-CORE-01",
            "Core Gateway Health API",
            severity,
            status,
            "Endpoint Down: Core Gateway Health API (API-CORE-01)",
            "Consecutive failures (3/3): TcpConnectionRefused — Connection refused",
            3,
            3005.4,
            new DateTime(2026, 11, 28, 18, 30, 0, DateTimeKind.Utc),
            null,
            null,
            null);

    [Fact]
    public void AlertChannel_CanNotify_EnforcesEnabledSeverityAndCooldownRules()
    {
        var now = new DateTime(2026, 11, 28, 19, 0, 0, DateTimeKind.Utc);
        var channel = new AlertChannel(
            "Pager Critical Slack",
            AlertChannelType.Slack,
            "http://localhost:5150/api/v1/alerts/simulator/slack",
            "super_secret_hmac_key",
            minSeverity: IncidentSeverity.Critical,
            cooldownMinutes: 5,
            isEnabled: true);

        // Severity filter: Warning below Critical threshold is blocked
        channel.CanNotify(IncidentSeverity.Warning, now).Should().BeFalse();
        channel.CanNotify(IncidentSeverity.Critical, now).Should().BeTrue();

        // Cooldown window suppresses repeat alerts until CooldownMinutes elapse
        channel.MarkNotified(now);
        channel.CanNotify(IncidentSeverity.Critical, now.AddMinutes(4).AddSeconds(59)).Should().BeFalse();
        channel.CanNotify(IncidentSeverity.Critical, now.AddMinutes(5)).Should().BeTrue();

        // Disabled channel never notifies
        channel.SetEnabled(false);
        channel.CanNotify(IncidentSeverity.Critical, now.AddMinutes(30)).Should().BeFalse();
        channel.CanNotifyResolution(IncidentSeverity.Critical).Should().BeFalse();
    }

    [Fact]
    public void AlertChannel_ZeroCooldown_AllowsImmediateBackToBackNotifications()
    {
        var now = new DateTime(2026, 11, 28, 19, 0, 0, DateTimeKind.Utc);
        var channel = new AlertChannel(
            "Instant Warning Hook",
            AlertChannelType.GenericWebhook,
            "https://hooks.example.com/pulsetrack",
            "secret_zero_cooldown",
            minSeverity: IncidentSeverity.Warning,
            cooldownMinutes: 0);

        channel.MarkNotified(now);
        channel.CanNotify(IncidentSeverity.Warning, now.AddSeconds(1)).Should().BeTrue();
        channel.CanNotify(IncidentSeverity.Critical, now.AddSeconds(1)).Should().BeTrue();
    }

    [Fact]
    public void AlertChannel_InvalidTargetUrlOrWeakSecret_ThrowsBusinessRuleValidationException()
    {
        var badUrl = () => new AlertChannel("Bad URL", AlertChannelType.Slack, "ftp://invalid.local", "valid_secret_123");
        badUrl.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "alert.invalid_target_url");

        var shortSecret = () => new AlertChannel("Weak Secret", AlertChannelType.Discord, "https://discord.com/api/webhooks/1/a", "short");
        shortSecret.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "alert.invalid_signing_secret");
    }

    [Fact]
    public void CreateAlertChannelValidator_ValidatesFieldsCleanly()
    {
        var validator = new CreateAlertChannelRequestValidator();

        var invalid = new CreateAlertChannelRequest(
            "No",
            AlertChannelType.Slack,
            "not-a-url",
            "123",
            IncidentSeverity.Warning,
            CooldownMinutes: 5000);

        var invalidResult = validator.Validate(invalid);
        invalidResult.IsValid.Should().BeFalse();
        invalidResult.Errors.Should().HaveCountGreaterThanOrEqualTo(4);

        var valid = new CreateAlertChannelRequest(
            "SRE Slack Alerts",
            AlertChannelType.Slack,
            "http://localhost:5150/api/v1/alerts/simulator/slack",
            "pt_sim_slack_secret_2026",
            IncidentSeverity.Warning,
            CooldownMinutes: 5);

        validator.Validate(valid).IsValid.Should().BeTrue();
    }

    [Fact]
    public void AlertPayloadBuilder_BuildsAuthenticSlackBlockKitAndDiscordEmbedPayloads()
    {
        var incident = CreateSampleIncident();
        var dispatchedAt = new DateTime(2026, 11, 28, 19, 15, 0, DateTimeKind.Utc);

        // Slack Block Kit verification
        var slackJson = AlertPayloadBuilder.BuildIncidentPayloadJson(
            AlertChannelType.Slack,
            AlertEventTypes.IncidentOpened,
            incident,
            dispatchedAt);

        using (var doc = JsonDocument.Parse(slackJson))
        {
            var root = doc.RootElement;
            root.GetProperty("text").GetString().Should().Contain("[CRITICAL]");
            var blocks = root.GetProperty("blocks");
            blocks.GetArrayLength().Should().Be(4);
            blocks[0].GetProperty("type").GetString().Should().Be("header");
            blocks[1].GetProperty("type").GetString().Should().Be("section");
            blocks[1].GetProperty("fields").GetArrayLength().Should().Be(6);
            blocks[3].GetProperty("type").GetString().Should().Be("context");
        }

        // Discord Embed verification
        var discordJson = AlertPayloadBuilder.BuildIncidentPayloadJson(
            AlertChannelType.Discord,
            AlertEventTypes.IncidentResolved,
            CreateSampleIncident(status: "Resolved"),
            dispatchedAt);

        using (var doc = JsonDocument.Parse(discordJson))
        {
            var root = doc.RootElement;
            root.GetProperty("username").GetString().Should().Be("PulseTrack Telemetry");
            root.GetProperty("content").GetString().Should().Contain("[RESOLVED]");
            var embed = root.GetProperty("embeds")[0];
            embed.GetProperty("color").GetInt32().Should().Be(0x10B981);
            embed.GetProperty("fields").GetArrayLength().Should().Be(6);
            embed.GetProperty("footer").GetProperty("text").GetString().Should().Contain(incident.Id.ToString());
        }

        // Generic Webhook envelope verification
        var genericJson = AlertPayloadBuilder.BuildIncidentPayloadJson(
            AlertChannelType.GenericWebhook,
            AlertEventTypes.IncidentOpened,
            incident,
            dispatchedAt);

        using (var doc = JsonDocument.Parse(genericJson))
        {
            var root = doc.RootElement;
            root.GetProperty("schemaVersion").GetString().Should().Be("1.0");
            root.GetProperty("eventType").GetString().Should().Be(AlertEventTypes.IncidentOpened);
            root.GetProperty("incident").GetProperty("endpointCode").GetString().Should().Be("API-CORE-01");
        }
    }

    [Fact]
    public void AlertPayloadBuilder_HmacSha256Signature_ComputesAndVerifiesDeterministically()
    {
        const string payload = "{\"eventType\":\"incident.opened\",\"endpoint\":\"API-CORE-01\"}";
        const string secret = "pt_unit_test_signing_secret_99";

        var signature = AlertPayloadBuilder.ComputeSignature(payload, secret);

        signature.Should().StartWith("sha256=");
        signature.Length.Should().Be("sha256=".Length + 64);
        AlertPayloadBuilder.VerifySignature(payload, secret, signature).Should().BeTrue();

        // Tampered body, wrong secret, or malformed header must fail verification
        AlertPayloadBuilder.VerifySignature(payload + " ", secret, signature).Should().BeFalse();
        AlertPayloadBuilder.VerifySignature(payload, "wrong_secret_99", signature).Should().BeFalse();
        AlertPayloadBuilder.VerifySignature(payload, secret, "sha256=deadbeef").Should().BeFalse();
        AlertPayloadBuilder.VerifySignature(payload, secret, null).Should().BeFalse();
    }
}
