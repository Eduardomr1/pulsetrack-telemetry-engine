using Microsoft.EntityFrameworkCore;
using PulseTrack.Application.Abstractions;
using PulseTrack.Domain.Entities;
using PulseTrack.Domain.Enums;

namespace PulseTrack.Infrastructure.Persistence;

public sealed class UnitOfWork(PulseTrackDbContext dbContext) : IUnitOfWork
{
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

public sealed class MonitoredEndpointRepository(PulseTrackDbContext dbContext) : IMonitoredEndpointRepository
{
    public async Task<IReadOnlyList<MonitoredEndpoint>> GetAllAsync(bool? onlyEnabled = null, CancellationToken cancellationToken = default)
    {
        var query = dbContext.MonitoredEndpoints.AsQueryable();
        if (onlyEnabled.HasValue)
        {
            query = query.Where(e => e.IsEnabled == onlyEnabled.Value);
        }

        return await query.OrderBy(e => e.Code).ToListAsync(cancellationToken);
    }

    public Task<MonitoredEndpoint?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.MonitoredEndpoints.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

    public Task<MonitoredEndpoint?> GetByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var normalized = code.Trim().ToUpperInvariant();
        return dbContext.MonitoredEndpoints.FirstOrDefaultAsync(e => e.Code == normalized, cancellationToken);
    }

    public async Task AddAsync(MonitoredEndpoint endpoint, CancellationToken cancellationToken = default) =>
        await dbContext.MonitoredEndpoints.AddAsync(endpoint, cancellationToken);

    public void Remove(MonitoredEndpoint endpoint) =>
        dbContext.MonitoredEndpoints.Remove(endpoint);
}

public sealed class IncidentRepository(PulseTrackDbContext dbContext) : IIncidentRepository
{
    public async Task<IReadOnlyList<TelemetryIncident>> GetRecentAsync(
        string? status = null,
        Guid? endpointId = null,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var q = dbContext.Incidents
            .AsNoTracking()
            .Include(i => i.Endpoint)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<IncidentStatus>(status, ignoreCase: true, out var parsedStatus))
        {
            q = q.Where(i => i.Status == parsedStatus);
        }

        if (endpointId.HasValue)
        {
            q = q.Where(i => i.EndpointId == endpointId.Value);
        }

        return await q
            .OrderByDescending(i => i.OpenedAtUtc)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    public Task<TelemetryIncident?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Incidents
            .Include(i => i.Endpoint)
            .FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

    public Task<TelemetryIncident?> GetActiveByEndpointIdAsync(Guid endpointId, CancellationToken cancellationToken = default) =>
        dbContext.Incidents
            .Include(i => i.Endpoint)
            .Where(i => i.EndpointId == endpointId && i.Status != IncidentStatus.Resolved)
            .OrderByDescending(i => i.OpenedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task AddAsync(TelemetryIncident incident, CancellationToken cancellationToken = default) =>
        await dbContext.Incidents.AddAsync(incident, cancellationToken);
}
