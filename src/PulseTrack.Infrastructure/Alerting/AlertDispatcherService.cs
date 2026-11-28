using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;
using PulseTrack.Application.Services;
using PulseTrack.Domain.Entities;
using PulseTrack.Domain.Enums;

namespace PulseTrack.Infrastructure.Alerting;

public sealed class AlertDispatcherService(
    IHttpClientFactory httpClientFactory,
    IAlertRepository alertRepository,
    IUnitOfWork unitOfWork,
    ILogger<AlertDispatcherService> logger) : IAlertDispatcher
{
    public const string HttpClientName = "PulseTrackAlerts";

    public async Task<IReadOnlyList<AlertDispatchLogDto>> DispatchIncidentAlertAsync(
        IncidentDto incident,
        string eventType,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.TryParse<IncidentSeverity>(incident.Severity, ignoreCase: true, out var severity))
        {
            severity = IncidentSeverity.Critical;
        }

        var enabledChannels = await alertRepository.GetChannelsAsync(onlyEnabled: true, cancellationToken);
        var now = DateTime.UtcNow;
        var isResolution = string.Equals(eventType, AlertEventTypes.IncidentResolved, StringComparison.OrdinalIgnoreCase);

        var eligibleChannels = enabledChannels
            .Where(ch => isResolution ? ch.CanNotifyResolution(severity) : ch.CanNotify(severity, now))
            .ToList();

        if (eligibleChannels.Count == 0)
        {
            return [];
        }

        var dispatched = new List<(AlertDispatchLog Log, AlertChannel Channel)>(eligibleChannels.Count);

        foreach (var channel in eligibleChannels)
        {
            var payloadJson = AlertPayloadBuilder.BuildIncidentPayloadJson(channel.ChannelType, eventType, incident, now);
            var log = await ExecuteWebhookAsync(channel, incident.Id, eventType, payloadJson, now, cancellationToken);

            channel.MarkNotified(now);
            await alertRepository.AddDispatchLogAsync(log, cancellationToken);
            dispatched.Add((log, channel));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return dispatched
            .Select(entry => AlertManagementService.MapDispatchLog(entry.Log, entry.Channel))
            .ToList();
    }

    public async Task<AlertDispatchLogDto> SendTestAlertAsync(
        AlertChannel channel,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var payloadJson = AlertPayloadBuilder.BuildTestPayloadJson(channel, now);
        var log = await ExecuteWebhookAsync(channel, incidentId: null, AlertEventTypes.AlertTest, payloadJson, now, cancellationToken);

        await alertRepository.AddDispatchLogAsync(log, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return AlertManagementService.MapDispatchLog(log, channel);
    }

    private async Task<AlertDispatchLog> ExecuteWebhookAsync(
        AlertChannel channel,
        Guid? incidentId,
        string eventType,
        string payloadJson,
        DateTime dispatchedAtUtc,
        CancellationToken cancellationToken)
    {
        var signature = AlertPayloadBuilder.ComputeSignature(payloadJson, channel.SigningSecret);
        var client = httpClientFactory.CreateClient(HttpClientName);
        var sw = Stopwatch.StartNew();

        int? statusCode = null;
        var succeeded = false;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, channel.TargetUrl)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
            };
            request.Headers.Add(AlertPayloadBuilder.SignatureHeaderName, signature);
            request.Headers.Add(AlertPayloadBuilder.EventHeaderName, eventType);
            request.Headers.Add(AlertPayloadBuilder.ChannelIdHeaderName, channel.Id.ToString("D"));

            using var response = await client.SendAsync(request, cancellationToken);
            statusCode = (int)response.StatusCode;
            succeeded = response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Failed to dispatch {EventType} alert to channel '{ChannelName}' ({ChannelType}) at {TargetUrl}.",
                eventType,
                channel.Name,
                channel.ChannelType,
                channel.TargetUrl);
        }
        finally
        {
            sw.Stop();
        }

        return new AlertDispatchLog(
            channel.Id,
            incidentId,
            eventType,
            payloadJson,
            signature,
            statusCode,
            succeeded,
            sw.Elapsed.TotalMilliseconds,
            dispatchedAtUtc);
    }
}
