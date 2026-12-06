using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.Services;

namespace PulseTrack.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);

        services.AddScoped<IEndpointManagementService, EndpointManagementService>();
        services.AddScoped<IIncidentService, IncidentService>();
        services.AddScoped<IAlertManagementService, AlertManagementService>();
        services.AddScoped<IMaintenanceService, MaintenanceService>();
        services.AddScoped<ITelemetryOrchestratorService, TelemetryOrchestratorService>();
        services.AddSingleton<ILatencyAnomalyDetector, LatencyAnomalyDetector>();

        return services;
    }
}
