using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using PulseTrack.Domain.Entities;

namespace PulseTrack.Infrastructure.Persistence;

public sealed class PulseTrackDbContext(DbContextOptions<PulseTrackDbContext> options) : DbContext(options)
{
    public DbSet<MonitoredEndpoint> MonitoredEndpoints => Set<MonitoredEndpoint>();
    public DbSet<ProbeSample> ProbeSamples => Set<ProbeSample>();
    public DbSet<TelemetryIncident> Incidents => Set<TelemetryIncident>();
    public DbSet<AlertChannel> AlertChannels => Set<AlertChannel>();
    public DbSet<AlertDispatchLog> AlertDispatchLogs => Set<AlertDispatchLog>();
    public DbSet<SloPolicy> SloPolicies => Set<SloPolicy>();
    public DbSet<MaintenanceWindow> MaintenanceWindows => Set<MaintenanceWindow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        var isSqlServer = Database.IsSqlServer();

        var endpoint = modelBuilder.Entity<MonitoredEndpoint>();
        if (isSqlServer)
        {
            endpoint.ToTable("MonitoredEndpoints", "telemetry");
        }
        else
        {
            endpoint.ToTable("MonitoredEndpoints");
        }

        endpoint.HasKey(x => x.Id);
        endpoint.Property(x => x.Code).HasMaxLength(32).IsRequired();
        endpoint.Property(x => x.Name).HasMaxLength(150).IsRequired();
        endpoint.Property(x => x.Protocol).HasConversion<string>().HasMaxLength(16).IsRequired();
        endpoint.Property(x => x.Target).HasMaxLength(500).IsRequired();
        endpoint.Property(x => x.EnvironmentTag).HasMaxLength(40).IsRequired();
        endpoint.Property(x => x.RegionTag).HasMaxLength(40).IsRequired();
        endpoint.Property(x => x.CurrentHealthState).HasConversion<string>().HasMaxLength(24).IsRequired();
        endpoint.HasIndex(x => x.Code).IsUnique();

        var sample = modelBuilder.Entity<ProbeSample>();
        if (isSqlServer)
        {
            sample.ToTable("ProbeSamples", "telemetry");
        }
        else
        {
            sample.ToTable("ProbeSamples");
        }

        sample.HasKey(x => x.Id);
        sample.Property(x => x.Id).ValueGeneratedOnAdd();
        sample.Property(x => x.Protocol).HasConversion<string>().HasMaxLength(16).IsRequired();
        sample.Property(x => x.ErrorCategory).HasConversion<string>().HasMaxLength(40).IsRequired();
        sample.Property(x => x.ErrorMessage).HasMaxLength(500);
        sample.Property(x => x.WorkerNode).HasMaxLength(80).IsRequired();
        sample.HasIndex(x => new { x.EndpointId, x.RecordedAtUtc });
        sample.HasOne<MonitoredEndpoint>()
            .WithMany()
            .HasForeignKey(x => x.EndpointId)
            .OnDelete(DeleteBehavior.Cascade);

        var incident = modelBuilder.Entity<TelemetryIncident>();
        if (isSqlServer)
        {
            incident.ToTable("Incidents", "telemetry");
        }
        else
        {
            incident.ToTable("Incidents");
        }

        incident.HasKey(x => x.Id);
        incident.Property(x => x.Severity).HasConversion<string>().HasMaxLength(20).IsRequired();
        incident.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        incident.Property(x => x.Title).HasMaxLength(240).IsRequired();
        incident.Property(x => x.RootCauseSummary).HasMaxLength(1000).IsRequired();
        incident.Property(x => x.AcknowledgedBy).HasMaxLength(120);
        incident.HasIndex(x => new { x.EndpointId, x.Status, x.OpenedAtUtc });
        incident.HasOne(x => x.Endpoint)
            .WithMany()
            .HasForeignKey(x => x.EndpointId)
            .OnDelete(DeleteBehavior.Cascade);

        var alertChannel = modelBuilder.Entity<AlertChannel>();
        if (isSqlServer)
        {
            alertChannel.ToTable("AlertChannels", "telemetry");
        }
        else
        {
            alertChannel.ToTable("AlertChannels");
        }

        alertChannel.HasKey(x => x.Id);
        alertChannel.Property(x => x.Name).HasMaxLength(120).IsRequired();
        alertChannel.Property(x => x.ChannelType).HasConversion<string>().HasMaxLength(24).IsRequired();
        alertChannel.Property(x => x.TargetUrl).HasMaxLength(500).IsRequired();
        alertChannel.Property(x => x.SigningSecret).HasMaxLength(128).IsRequired();
        alertChannel.Property(x => x.MinSeverity).HasConversion<string>().HasMaxLength(20).IsRequired();
        alertChannel.HasIndex(x => new { x.IsEnabled, x.MinSeverity });

        var dispatchLog = modelBuilder.Entity<AlertDispatchLog>();
        if (isSqlServer)
        {
            dispatchLog.ToTable("AlertDispatchLogs", "telemetry");
        }
        else
        {
            dispatchLog.ToTable("AlertDispatchLogs");
        }

        dispatchLog.HasKey(x => x.Id);
        dispatchLog.Property(x => x.Id).ValueGeneratedOnAdd();
        dispatchLog.Property(x => x.EventType).HasMaxLength(40).IsRequired();
        dispatchLog.Property(x => x.PayloadJson).IsRequired();
        dispatchLog.Property(x => x.SignatureHeader).HasMaxLength(128).IsRequired();
        dispatchLog.HasIndex(x => new { x.AlertChannelId, x.DispatchedAtUtc });
        dispatchLog.HasOne(x => x.AlertChannel)
            .WithMany()
            .HasForeignKey(x => x.AlertChannelId)
            .OnDelete(DeleteBehavior.Cascade);
        dispatchLog.HasOne<TelemetryIncident>()
            .WithMany()
            .HasForeignKey(x => x.IncidentId)
            .OnDelete(DeleteBehavior.SetNull);

        var sloPolicy = modelBuilder.Entity<SloPolicy>();
        if (isSqlServer)
        {
            sloPolicy.ToTable("SloPolicies", "telemetry");
        }
        else
        {
            sloPolicy.ToTable("SloPolicies");
        }

        sloPolicy.HasKey(x => x.Id);
        sloPolicy.Property(x => x.Name).HasMaxLength(140).IsRequired();
        sloPolicy.HasIndex(x => x.EndpointId).IsUnique();
        sloPolicy.HasOne(x => x.Endpoint)
            .WithMany()
            .HasForeignKey(x => x.EndpointId)
            .OnDelete(DeleteBehavior.Cascade);

        var maintenanceWindow = modelBuilder.Entity<MaintenanceWindow>();
        if (isSqlServer)
        {
            maintenanceWindow.ToTable("MaintenanceWindows", "telemetry");
        }
        else
        {
            maintenanceWindow.ToTable("MaintenanceWindows");
        }

        maintenanceWindow.HasKey(x => x.Id);
        maintenanceWindow.Property(x => x.Title).HasMaxLength(160).IsRequired();
        maintenanceWindow.Property(x => x.Reason).HasMaxLength(500).IsRequired();
        maintenanceWindow.Property(x => x.CreatedBy).HasMaxLength(120).IsRequired();
        maintenanceWindow.HasIndex(x => new { x.EndpointId, x.IsCancelled, x.StartsAtUtc, x.EndsAtUtc });
        maintenanceWindow.HasOne(x => x.Endpoint)
            .WithMany()
            .HasForeignKey(x => x.EndpointId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class PulseTrackDbContextFactory : IDesignTimeDbContextFactory<PulseTrackDbContext>
{
    public PulseTrackDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<PulseTrackDbContext>();
        var conn = Environment.GetEnvironmentVariable("PULSETRACK_SQLSERVER_CONNECTION")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=PulseTrackDb;Trusted_Connection=True;TrustServerCertificate=True;";

        optionsBuilder.UseSqlServer(conn, sql =>
        {
            sql.MigrationsAssembly(typeof(PulseTrackDbContext).Assembly.FullName);
            sql.EnableRetryOnFailure(3);
        });

        return new PulseTrackDbContext(optionsBuilder.Options);
    }
}
