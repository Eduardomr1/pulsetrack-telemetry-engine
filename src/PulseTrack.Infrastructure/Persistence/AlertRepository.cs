using Microsoft.EntityFrameworkCore;
using PulseTrack.Application.Abstractions;
using PulseTrack.Domain.Entities;

namespace PulseTrack.Infrastructure.Persistence;

public sealed class AlertRepository(PulseTrackDbContext dbContext) : IAlertRepository
{
    public async Task<IReadOnlyList<AlertChannel>> GetChannelsAsync(
        bool? onlyEnabled = null,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.AlertChannels.AsQueryable();
        if (onlyEnabled.HasValue)
        {
            query = query.Where(c => c.IsEnabled == onlyEnabled.Value);
        }

        return await query
            .OrderByDescending(c => c.CreatedAtUtc)
            .ThenBy(c => c.Name)
            .ToListAsync(cancellationToken);
    }

    public Task<AlertChannel?> GetChannelByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.AlertChannels.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<AlertChannel?> GetChannelByIdReadOnlyAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.AlertChannels
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public async Task AddChannelAsync(AlertChannel channel, CancellationToken cancellationToken = default) =>
        await dbContext.AlertChannels.AddAsync(channel, cancellationToken);

    public void RemoveChannel(AlertChannel channel) =>
        dbContext.AlertChannels.Remove(channel);

    public async Task AddDispatchLogAsync(AlertDispatchLog log, CancellationToken cancellationToken = default) =>
        await dbContext.AlertDispatchLogs.AddAsync(log, cancellationToken);

    public async Task<IReadOnlyList<AlertDispatchLog>> GetRecentDispatchesAsync(
        Guid? channelId = null,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.AlertDispatchLogs
            .AsNoTracking()
            .Include(l => l.AlertChannel)
            .AsQueryable();

        if (channelId.HasValue)
        {
            query = query.Where(l => l.AlertChannelId == channelId.Value);
        }

        return await query
            .OrderByDescending(l => l.DispatchedAtUtc)
            .ThenByDescending(l => l.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }
}
