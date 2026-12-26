using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PulseTrack.Infrastructure.Alerting;
using PulseTrack.Infrastructure.Persistence;
using PulseTrack.Infrastructure.Probing;
using Xunit;

namespace PulseTrack.IntegrationTests.TestInfrastructure;

public sealed class PulseTrackWebAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private SqliteConnection _sqliteConnection = null!;

    public Task InitializeAsync()
    {
        _sqliteConnection = new SqliteConnection("Data Source=:memory:");
        return _sqliteConnection.OpenAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("Database:SeedOnStartup", "true");
        builder.UseSetting("Diagnostics:SelfBaseUrl", "http://localhost");
        builder.UseSetting("Worker:EmbeddedProbeSchedulerEnabled", "false");
        builder.UseSetting("Observability:MetricsScrapeCacheMs", "0");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IDbContextOptionsConfiguration<PulseTrackDbContext>>();
            services.RemoveAll<DbContextOptions<PulseTrackDbContext>>();
            services.RemoveAll<PulseTrackDbContext>();

            services.AddDbContext<PulseTrackDbContext>(options =>
            {
                options.UseSqlite(_sqliteConnection);
            });

            // Route HTTP prober requests to in-memory TestServer so self-diagnostics probes execute over HTTP
            services.AddHttpClient(HttpEndpointProbeExecutor.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => Server.CreateHandler());

            // Route alert webhook dispatches to in-memory TestServer so built-in HMAC simulators execute end-to-end
            services.AddHttpClient(AlertDispatcherService.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => Server.CreateHandler());
        });
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _sqliteConnection.DisposeAsync();
    }
}
