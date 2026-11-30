using Microsoft.EntityFrameworkCore;
using PulseTrack.Application.Abstractions;
using PulseTrack.Domain.Entities;

namespace PulseTrack.Infrastructure.Persistence;

public sealed class SloRepository(PulseTrackDbContext dbContext) : ISloRepository
{
    public async Task<IReadOnlyList<SloPolicy>> GetAllAsync(
        bool? onlyEnabled = null,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.SloPolicies
            .Include(p => p.Endpoint)
            .AsQueryable();

        if (onlyEnabled.HasValue)
        {
            query = query.Where(p => p.IsEnabled == onlyEnabled.Value);
        }

        return await query
            .OrderBy(p => p.Name)
            .ToListAsync(cancellationToken);
    }

    public Task<SloPolicy?> GetByEndpointIdAsync(Guid endpointId, CancellationToken cancellationToken = default) =>
        dbContext.SloPolicies
            .Include(p => p.Endpoint)
            .FirstOrDefaultAsync(p => p.EndpointId == endpointId, cancellationToken);

    public async Task AddAsync(SloPolicy policy, CancellationToken cancellationToken = default) =>
        await dbContext.SloPolicies.AddAsync(policy, cancellationToken);
}

public sealed class MaintenanceWindowRepository(PulseTrackDbContext dbContext) : IMaintenanceWindowRepository
{
    public async Task<IReadOnlyList<MaintenanceWindow>> GetAllAsync(
        bool includePast = true,
        bool includeCancelled = false,
        Guid? endpointId = null,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var query = dbContext.MaintenanceWindows
            .AsNoTracking()
            .Include(w => w.Endpoint)
            .AsQueryable();

        if (!includeCancelled)
        {
            query = query.Where(w => !w.IsCancelled);
        }

        if (endpointId.HasValue)
        {
            query = query.Where(w => w.EndpointId == null || w.EndpointId == endpointId.Value);
        }

        var items = await query
            .OrderByDescending(w => w.StartsAtUtc)
            .ToListAsync(cancellationToken);

        if (!includePast)
        {
            items = items.Where(w => w.EndsAtUtc > now).ToList();
        }

        return items;
    }

    public async Task<IReadOnlyList<MaintenanceWindow>> GetActiveForEndpointAsync(
        Guid endpointId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        var candidates = await dbContext.MaintenanceWindows
            .AsNoTracking()
            .Where(w => !w.IsCancelled && (w.EndpointId == null || w.EndpointId == endpointId))
            .ToListAsync(cancellationToken);

        return candidates.Where(w => w.IsActiveForEndpointAt(endpointId, utcNow)).ToList();
    }

    public Task<MaintenanceWindow?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.MaintenanceWindows
            .Include(w => w.Endpoint)
            .FirstOrDefaultAsync(w => w.Id == id, cancellationToken);

    public async Task AddAsync(MaintenanceWindow window, CancellationToken cancellationToken = default) =>
        await dbContext.MaintenanceWindows.AddAsync(window, cancellationToken);
}
