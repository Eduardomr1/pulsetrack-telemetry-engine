using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Entities;
using PulseTrack.Domain.Exceptions;

namespace PulseTrack.Application.Services;

public interface IAlertManagementService
{
    Task<IReadOnlyList<AlertChannelDto>> GetChannelsAsync(CancellationToken cancellationToken = default);
    Task<AlertChannelDto> CreateChannelAsync(CreateAlertChannelRequest request, CancellationToken cancellationToken = default);
    Task<AlertChannelDto> ToggleChannelAsync(Guid id, bool? isEnabled = null, CancellationToken cancellationToken = default);
    Task DeleteChannelAsync(Guid id, CancellationToken cancellationToken = default);
    Task<AlertDispatchLogDto> SendTestAlertAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AlertDispatchLogDto>> GetRecentDispatchesAsync(Guid? channelId = null, int limit = 50, CancellationToken cancellationToken = default);
}

public sealed class AlertManagementService(
    IAlertRepository alertRepository,
    IAlertDispatcher alertDispatcher,
    IUnitOfWork unitOfWork) : IAlertManagementService
{
    public async Task<IReadOnlyList<AlertChannelDto>> GetChannelsAsync(CancellationToken cancellationToken = default)
    {
        var channels = await alertRepository.GetChannelsAsync(onlyEnabled: null, cancellationToken);
        return channels.Select(MapChannel).ToList();
    }

    public async Task<AlertChannelDto> CreateChannelAsync(CreateAlertChannelRequest request, CancellationToken cancellationToken = default)
    {
        var channel = new AlertChannel(
            request.Name,
            request.ChannelType,
            request.TargetUrl,
            request.SigningSecret,
            request.MinSeverity,
            request.CooldownMinutes,
            request.IsEnabled);

        await alertRepository.AddChannelAsync(channel, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return MapChannel(channel);
    }

    public async Task<AlertChannelDto> ToggleChannelAsync(Guid id, bool? isEnabled = null, CancellationToken cancellationToken = default)
    {
        var channel = await alertRepository.GetChannelByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(AlertChannel), id);

        channel.SetEnabled(isEnabled ?? !channel.IsEnabled);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return MapChannel(channel);
    }

    public async Task DeleteChannelAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var channel = await alertRepository.GetChannelByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(AlertChannel), id);

        alertRepository.RemoveChannel(channel);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task<AlertDispatchLogDto> SendTestAlertAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var channel = await alertRepository.GetChannelByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(AlertChannel), id);

        return await alertDispatcher.SendTestAlertAsync(channel, cancellationToken);
    }

    public async Task<IReadOnlyList<AlertDispatchLogDto>> GetRecentDispatchesAsync(
        Guid? channelId = null,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var logs = await alertRepository.GetRecentDispatchesAsync(channelId, Math.Clamp(limit, 1, 200), cancellationToken);
        return logs.Select(log => MapDispatchLog(log, log.AlertChannel)).ToList();
    }

    public static AlertChannelDto MapChannel(AlertChannel channel) =>
        new(
            channel.Id,
            channel.Name,
            channel.ChannelType.ToString(),
            channel.TargetUrl,
            MaskSecret(channel.SigningSecret),
            channel.MinSeverity.ToString(),
            channel.CooldownMinutes,
            channel.IsEnabled,
            channel.LastNotifiedAtUtc,
            channel.CreatedAtUtc);

    public static AlertDispatchLogDto MapDispatchLog(AlertDispatchLog log, AlertChannel? channel) =>
        new(
            log.Id,
            log.AlertChannelId,
            channel?.Name ?? "Deleted Channel",
            channel?.ChannelType.ToString() ?? "Unknown",
            log.IncidentId,
            log.EventType,
            log.PayloadJson,
            log.SignatureHeader,
            log.HttpStatusCode,
            log.Succeeded,
            log.DurationMs,
            log.DispatchedAtUtc);

    public static string MaskSecret(string secret)
    {
        if (string.IsNullOrEmpty(secret))
        {
            return "****";
        }

        if (secret.Length <= 6)
        {
            return new string('*', secret.Length);
        }

        return $"{secret[..3]}••••••{secret[^4..]}";
    }
}
