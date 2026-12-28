using PingBoard.Domain.Enums;

namespace PingBoard.Application.Features.PublicStatus;

/// <summary>
/// Sanitized public monitor status item. Intentionally omits internal URLs, headers, and raw error details.
/// </summary>
public sealed record PublicMonitorStatusDto(
    string Name,
    MonitorState State,
    double? Uptime24hPercent,
    DateTimeOffset? LastCheckedAtUtc);

public sealed record PublicIncidentDto(
    string MonitorName,
    IncidentType Type,
    DateTimeOffset StartedAtUtc);

public sealed record PublicStatusPageDto(
    string OverallStatus,
    IReadOnlyList<PublicMonitorStatusDto> Services,
    IReadOnlyList<PublicIncidentDto> ActiveIncidents,
    DateTimeOffset GeneratedAtUtc);

public interface IPublicStatusService
{
    Task<PublicStatusPageDto> GetStatusAsync(CancellationToken cancellationToken);
}
