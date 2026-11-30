using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Entities;

namespace PulseTrack.Application.Abstractions;

public interface ISloRepository
{
    Task<IReadOnlyList<SloPolicy>> GetAllAsync(bool? onlyEnabled = null, CancellationToken cancellationToken = default);
    Task<SloPolicy?> GetByEndpointIdAsync(Guid endpointId, CancellationToken cancellationToken = default);
    Task AddAsync(SloPolicy policy, CancellationToken cancellationToken = default);
}

public interface IMaintenanceWindowRepository
{
    Task<IReadOnlyList<MaintenanceWindow>> GetAllAsync(
        bool includePast = true,
        bool includeCancelled = false,
        Guid? endpointId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MaintenanceWindow>> GetActiveForEndpointAsync(
        Guid endpointId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<MaintenanceWindow?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task AddAsync(MaintenanceWindow window, CancellationToken cancellationToken = default);
}

public interface ISloEvaluationService
{
    Task<IReadOnlyList<SloComplianceStatusDto>> GetComplianceStatusAsync(
        Guid? endpointId = null,
        CancellationToken cancellationToken = default);

    Task<SloComplianceStatusDto> UpsertPolicyAsync(
        Guid endpointId,
        UpsertSloPolicyRequest request,
        CancellationToken cancellationToken = default);
}
