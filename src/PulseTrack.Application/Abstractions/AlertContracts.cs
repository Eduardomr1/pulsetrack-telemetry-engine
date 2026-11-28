using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Entities;

namespace PulseTrack.Application.Abstractions;

public interface IAlertRepository
{
    Task<IReadOnlyList<AlertChannel>> GetChannelsAsync(bool? onlyEnabled = null, CancellationToken cancellationToken = default);
    Task<AlertChannel?> GetChannelByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<AlertChannel?> GetChannelByIdReadOnlyAsync(Guid id, CancellationToken cancellationToken = default);
    Task AddChannelAsync(AlertChannel channel, CancellationToken cancellationToken = default);
    void RemoveChannel(AlertChannel channel);
    Task AddDispatchLogAsync(AlertDispatchLog log, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AlertDispatchLog>> GetRecentDispatchesAsync(Guid? channelId = null, int limit = 50, CancellationToken cancellationToken = default);
}

public interface IAlertDispatcher
{
    Task<IReadOnlyList<AlertDispatchLogDto>> DispatchIncidentAlertAsync(
        IncidentDto incident,
        string eventType,
        CancellationToken cancellationToken = default);

    Task<AlertDispatchLogDto> SendTestAlertAsync(
        AlertChannel channel,
        CancellationToken cancellationToken = default);
}
