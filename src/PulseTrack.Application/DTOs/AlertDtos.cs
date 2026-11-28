using PulseTrack.Domain.Enums;

namespace PulseTrack.Application.DTOs;

public sealed record CreateAlertChannelRequest(
    string Name,
    AlertChannelType ChannelType,
    string TargetUrl,
    string SigningSecret,
    IncidentSeverity MinSeverity = IncidentSeverity.Warning,
    int CooldownMinutes = 5,
    bool IsEnabled = true);

public sealed record ToggleAlertChannelRequest(bool? IsEnabled = null);

public sealed record AlertChannelDto(
    Guid Id,
    string Name,
    string ChannelType,
    string TargetUrl,
    string SigningSecretPreview,
    string MinSeverity,
    int CooldownMinutes,
    bool IsEnabled,
    DateTime? LastNotifiedAtUtc,
    DateTime CreatedAtUtc);

public sealed record AlertDispatchLogDto(
    long Id,
    Guid AlertChannelId,
    string ChannelName,
    string ChannelType,
    Guid? IncidentId,
    string EventType,
    string PayloadJson,
    string SignatureHeader,
    int? HttpStatusCode,
    bool Succeeded,
    double DurationMs,
    DateTime DispatchedAtUtc);

public sealed record AlertSimulatorReceiptDto(
    bool Accepted,
    string ChannelType,
    string EventType,
    bool SignatureVerified,
    string ReceivedSignature,
    DateTime ReceivedAtUtc);
