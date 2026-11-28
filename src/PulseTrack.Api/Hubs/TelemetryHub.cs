using Microsoft.AspNetCore.SignalR;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;

namespace PulseTrack.Api.Hubs;

public interface ITelemetryHubClient
{
    Task ReceiveProbeSample(LiveProbeEventDto probeEvent);
    Task ReceiveIncidentUpdate(IncidentDto incident);
    Task ReceiveBatchFlushStats(BatchFlushEventDto batchEvent);
}

public sealed class TelemetryHub : Hub<ITelemetryHubClient>
{
    public Task SubscribeToEndpoint(Guid endpointId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, $"endpoint:{endpointId:N}");

    public Task UnsubscribeFromEndpoint(Guid endpointId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, $"endpoint:{endpointId:N}");
}

public sealed class SignalRTelemetryBroadcaster(IHubContext<TelemetryHub, ITelemetryHubClient> hubContext)
    : ITelemetryBroadcaster
{
    public Task BroadcastProbeSampleAsync(LiveProbeEventDto probeEvent, CancellationToken cancellationToken = default) =>
        hubContext.Clients.All.ReceiveProbeSample(probeEvent);

    public Task BroadcastIncidentUpdateAsync(IncidentDto incident, CancellationToken cancellationToken = default) =>
        hubContext.Clients.All.ReceiveIncidentUpdate(incident);

    public Task BroadcastBatchFlushAsync(BatchFlushEventDto batchEvent, CancellationToken cancellationToken = default) =>
        hubContext.Clients.All.ReceiveBatchFlushStats(batchEvent);
}
