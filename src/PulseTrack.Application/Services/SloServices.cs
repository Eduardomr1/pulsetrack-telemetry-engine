using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Entities;
using PulseTrack.Domain.Exceptions;

namespace PulseTrack.Application.Services;

public interface IMaintenanceService
{
    Task<IReadOnlyList<MaintenanceWindowDto>> GetWindowsAsync(
        bool includePast = true,
        bool includeCancelled = false,
        Guid? endpointId = null,
        CancellationToken cancellationToken = default);

    Task<MaintenanceWindowDto> CreateWindowAsync(
        CreateMaintenanceWindowRequest request,
        CancellationToken cancellationToken = default);

    Task<MaintenanceWindowDto> CancelWindowAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<bool> IsEndpointInMaintenanceAsync(
        Guid endpointId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);
}

public sealed class MaintenanceService(
    IMaintenanceWindowRepository maintenanceRepository,
    IMonitoredEndpointRepository endpointRepository,
    IUnitOfWork unitOfWork) : IMaintenanceService
{
    public async Task<IReadOnlyList<MaintenanceWindowDto>> GetWindowsAsync(
        bool includePast = true,
        bool includeCancelled = false,
        Guid? endpointId = null,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var windows = await maintenanceRepository.GetAllAsync(includePast, includeCancelled, endpointId, cancellationToken);
        return windows.Select(w => MapWindow(w, now)).ToList();
    }

    public async Task<MaintenanceWindowDto> CreateWindowAsync(
        CreateMaintenanceWindowRequest request,
        CancellationToken cancellationToken = default)
    {
        MonitoredEndpoint? endpoint = null;
        if (request.EndpointId.HasValue)
        {
            endpoint = await endpointRepository.GetByIdAsync(request.EndpointId.Value, cancellationToken)
                ?? throw new NotFoundException(nameof(MonitoredEndpoint), request.EndpointId.Value);
        }

        var window = new MaintenanceWindow(
            request.EndpointId,
            request.Title,
            request.Reason,
            request.StartsAtUtc,
            request.EndsAtUtc,
            request.CreatedBy);

        await maintenanceRepository.AddAsync(window, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return MapWindow(window, DateTime.UtcNow, endpoint);
    }

    public async Task<MaintenanceWindowDto> CancelWindowAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var window = await maintenanceRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(MaintenanceWindow), id);

        window.Cancel();
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return MapWindow(window, DateTime.UtcNow);
    }

    public async Task<bool> IsEndpointInMaintenanceAsync(
        Guid endpointId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        var activeWindows = await maintenanceRepository.GetActiveForEndpointAsync(endpointId, utcNow, cancellationToken);
        return activeWindows.Any(w => w.IsActiveForEndpointAt(endpointId, utcNow));
    }

    public static MaintenanceWindowDto MapWindow(
        MaintenanceWindow window,
        DateTime utcNow,
        MonitoredEndpoint? resolvedEndpoint = null)
    {
        var endpoint = resolvedEndpoint ?? window.Endpoint;
        return new MaintenanceWindowDto(
            window.Id,
            window.EndpointId,
            endpoint?.Code,
            endpoint?.Name,
            window.IsGlobal,
            window.Title,
            window.Reason,
            window.StartsAtUtc,
            window.EndsAtUtc,
            window.CreatedBy,
            window.IsCancelled,
            window.IsActiveAt(utcNow),
            window.GetStatusAt(utcNow),
            window.CreatedAtUtc);
    }
}
