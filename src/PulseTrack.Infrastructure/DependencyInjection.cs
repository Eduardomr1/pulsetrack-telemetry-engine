using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;
using PulseTrack.Infrastructure.Alerting;
using PulseTrack.Infrastructure.Analytics;
using PulseTrack.Infrastructure.Ingestion;
using PulseTrack.Infrastructure.Persistence;
using PulseTrack.Infrastructure.Probing;
using PulseTrack.Infrastructure.Reporting;

namespace PulseTrack.Infrastructure;

public sealed class NoOpTelemetryBroadcaster : ITelemetryBroadcaster
{
    public Task BroadcastProbeSampleAsync(LiveProbeEventDto probeEvent, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task BroadcastIncidentUpdateAsync(IncidentDto incident, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task BroadcastBatchFlushAsync(BatchFlushEventDto batchEvent, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var provider = configuration["Database:Provider"] ?? "SqlServer";
        var connectionString = configuration.GetConnectionString("DefaultConnection");

        services.AddDbContext<PulseTrackDbContext>(options =>
        {
            if (string.Equals(provider, "Sqlite", StringComparison.OrdinalIgnoreCase))
            {
                options.UseSqlite(connectionString ?? "Data Source=pulsetrack-dev.db");
            }
            else
            {
                options.UseSqlServer(
                    connectionString ?? "Server=(localdb)\\MSSQLLocalDB;Database=PulseTrackDb;Trusted_Connection=True;TrustServerCertificate=True;",
                    sql =>
                    {
                        sql.MigrationsAssembly(typeof(PulseTrackDbContext).Assembly.FullName);
                        sql.EnableRetryOnFailure(5, TimeSpan.FromSeconds(10), null);
                    });
            }
        });

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IMonitoredEndpointRepository, MonitoredEndpointRepository>();
        services.AddScoped<IIncidentRepository, IncidentRepository>();
        services.AddScoped<IAlertRepository, AlertRepository>();
        services.AddScoped<IAlertDispatcher, AlertDispatcherService>();
        services.AddScoped<ISloRepository, SloRepository>();
        services.AddScoped<IMaintenanceWindowRepository, MaintenanceWindowRepository>();
        services.AddScoped<ISloEvaluationService, DapperSloEvaluationService>();
        services.AddScoped<IProbeSampleStore, SqlServerBatchSampleStore>();
        services.AddScoped<ITelemetryAnalyticsService, DapperTelemetryAnalyticsService>();
        services.AddScoped<ITelemetryAnomalyQueryService, TelemetryAnomalyQueryService>();
        services.AddScoped<DatabaseSeeder>();

        services.AddSingleton<ITelemetryIngestionChannel>(_ =>
            new TelemetryIngestionChannel(configuration.GetValue("Telemetry:ChannelCapacity", 10_000)));

        services.AddHttpClient(HttpEndpointProbeExecutor.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(HttpEndpointProbeExecutor.CreateInstrumentedHandler);

        services.AddHttpClient(AlertDispatcherService.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(configuration.GetValue("Alerting:TimeoutSeconds", 10));
        });

        services.AddSingleton<TcpSocketProbeExecutor>();
        services.AddSingleton<HttpEndpointProbeExecutor>();
        services.AddSingleton<IProbeExecutor, CompositeProbeExecutor>();
        services.AddSingleton<ITelemetryReportExporter, CsvTelemetryReportExporter>();

        services.TryAddSingleton<ITelemetryBroadcaster, NoOpTelemetryBroadcaster>();

        return services;
    }
}
