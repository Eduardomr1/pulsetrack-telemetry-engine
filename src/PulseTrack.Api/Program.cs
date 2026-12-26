using System.Text.Json.Serialization;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using PulseTrack.Api.BackgroundServices;
using PulseTrack.Api.Hubs;
using PulseTrack.Api.Middleware;
using PulseTrack.Api.Observability;
using PulseTrack.Application;
using PulseTrack.Application.Abstractions;
using PulseTrack.Infrastructure;
using PulseTrack.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddSignalR()
    .AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddSingleton<ITelemetryBroadcaster, SignalRTelemetryBroadcaster>();
builder.Services.AddSingleton<PulseTrackMetrics>();

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(
        serviceName: "pulsetrack-api",
        serviceVersion: "2.0.0"))
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddMeter(PulseTrackMetrics.MeterName)
        .AddPrometheusExporter(options =>
        {
            options.ScrapeResponseCacheDurationMilliseconds =
                builder.Configuration.GetValue("Observability:MetricsScrapeCacheMs", 300);
        }));

builder.Services.AddHostedService<BatchFlushBackgroundService>();
builder.Services.AddHostedService<ProbeSchedulerBackgroundService>();

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddControllers(options =>
    {
        options.Filters.Add<FluentValidationActionFilter>();
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddCors(options =>
{
    options.AddPolicy("TelemetrySpaCors", policy =>
    {
        var origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
            ?? ["http://localhost:5173", "http://localhost:5250", "http://localhost:3000"];

        policy.WithOrigins(origins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials(); // Required by SignalR WebSockets
    });
});

builder.Services.AddHealthChecks()
    .AddDbContextCheck<PulseTrackDbContext>("database");

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new()
    {
        Title = "PulseTrack Telemetry Engine API",
        Version = "v1",
        Description = "High-throughput .NET 9 API & TCP Socket Telemetry Engine with SignalR live streaming and SQL Server TVP time-series batch ingestion."
    });
});

var app = builder.Build();

app.UseExceptionHandler();

if (app.Environment.IsDevelopment() || app.Configuration.GetValue("Swagger:Enabled", true))
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "PulseTrack Telemetry Engine API v1");
        options.RoutePrefix = "swagger";
    });
}

app.UseCors("TelemetrySpaCors");
app.Use(async (context, next) =>
{
    await next();

    if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
    {
        var metrics = context.RequestServices.GetRequiredService<PulseTrackMetrics>();
        var segments = context.Request.Path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var routeGroup = segments is { Length: >= 3 } ? segments[2] : "api";
        metrics.RecordApiRequest(context.Request.Method, routeGroup, context.Response.StatusCode);
    }
});
app.MapControllers();
app.MapHub<TelemetryHub>("/hubs/telemetry");
app.MapHealthChecks("/health");
app.MapPrometheusScrapingEndpoint("/metrics");
app.MapGet("/", () => Results.Ok(new
{
    service = "PulseTrack Telemetry Engine API",
    version = "2.0.0",
    signalRHub = "/hubs/telemetry",
    swagger = "/swagger",
    health = "/health",
    metrics = "/metrics"
}));

if (app.Configuration.GetValue("Database:SeedOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();
    await seeder.SeedAsync(app.Configuration["Diagnostics:SelfBaseUrl"]);
}

app.Run();

public partial class Program;
