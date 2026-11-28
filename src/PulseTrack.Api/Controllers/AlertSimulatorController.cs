using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;
using PulseTrack.Infrastructure.Alerting;

namespace PulseTrack.Api.Controllers;

/// <summary>
/// Built-in HMAC-SHA256 verifying webhook receiver simulating Slack, Discord, and Generic Webhook targets.
/// </summary>
[ApiController]
[Route("api/v1/alerts/simulator")]
public sealed class AlertSimulatorController(
    IAlertRepository alertRepository,
    ILogger<AlertSimulatorController> logger) : ControllerBase
{
    [HttpPost("{channelType}")]
    [ProducesResponseType(typeof(AlertSimulatorReceiptDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ReceiveSimulatedAlert(
        string channelType,
        CancellationToken cancellationToken)
    {
        string rawBody;
        using (var reader = new StreamReader(Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true))
        {
            rawBody = await reader.ReadToEndAsync(cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return BuildProblem(StatusCodes.Status400BadRequest, "Empty Alert Payload", "alert.empty_payload", "Webhook request body must contain a JSON payload.");
        }

        try
        {
            using var _ = JsonDocument.Parse(rawBody);
        }
        catch (JsonException)
        {
            return BuildProblem(StatusCodes.Status400BadRequest, "Malformed JSON", "alert.invalid_json", "Webhook request body is not valid JSON.");
        }

        var signatureHeader = Request.Headers[AlertPayloadBuilder.SignatureHeaderName].ToString();
        if (string.IsNullOrWhiteSpace(signatureHeader))
        {
            return BuildProblem(
                StatusCodes.Status401Unauthorized,
                "Missing HMAC Signature",
                "alert.missing_signature",
                $"Header '{AlertPayloadBuilder.SignatureHeaderName}' is required.");
        }

        var verified = false;
        var channelIdHeader = Request.Headers[AlertPayloadBuilder.ChannelIdHeaderName].ToString();
        if (Guid.TryParse(channelIdHeader, out var channelId))
        {
            var channel = await alertRepository.GetChannelByIdReadOnlyAsync(channelId, cancellationToken);
            if (channel is not null)
            {
                verified = AlertPayloadBuilder.VerifySignature(rawBody, channel.SigningSecret, signatureHeader);
            }
        }
        else
        {
            var channels = await alertRepository.GetChannelsAsync(onlyEnabled: null, cancellationToken);
            verified = channels.Any(ch => AlertPayloadBuilder.VerifySignature(rawBody, ch.SigningSecret, signatureHeader));
        }

        if (!verified)
        {
            logger.LogWarning("Rejected simulated {ChannelType} alert with invalid HMAC signature.", channelType);
            return BuildProblem(
                StatusCodes.Status401Unauthorized,
                "Invalid HMAC Signature",
                "alert.invalid_signature",
                "The X-PulseTrack-Signature-256 HMAC-SHA256 digest did not match any registered channel signing secret.");
        }

        var eventType = Request.Headers[AlertPayloadBuilder.EventHeaderName].ToString();
        if (string.IsNullOrWhiteSpace(eventType))
        {
            eventType = "webhook.received";
        }

        logger.LogInformation("Accepted verified simulated {ChannelType} alert ({EventType}).", channelType, eventType);

        var receipt = new AlertSimulatorReceiptDto(
            Accepted: true,
            ChannelType: channelType.Trim().ToLowerInvariant(),
            EventType: eventType,
            SignatureVerified: true,
            ReceivedSignature: signatureHeader,
            ReceivedAtUtc: DateTime.UtcNow);

        return Accepted(receipt);
    }

    private ObjectResult BuildProblem(int statusCode, string title, string errorCode, string detail)
    {
        var problem = new ProblemDetails
        {
            Type = $"https://httpstatuses.io/{statusCode}",
            Title = title,
            Status = statusCode,
            Detail = detail,
            Instance = HttpContext.Request.Path
        };
        problem.Extensions["errorCode"] = errorCode;
        problem.Extensions["timestampUtc"] = DateTime.UtcNow;

        return new ObjectResult(problem)
        {
            StatusCode = statusCode,
            ContentTypes = { "application/problem+json" }
        };
    }
}
