using PingBoard.Domain.Enums;

namespace PingBoard.Application.Features.Dashboard;

public sealed record DashboardMonitorItemDto(
    Guid Id,
    string Name,
    string Url,
    MonitorState State,
    bool IsPaused,
    bool IsPublic,
    int? LastLatencyMs,
    int? LastStatusCode,
    ErrorType LastErrorType,
    DateTimeOffset? LastCheckedAt,
    DateTimeOffset? SslExpiresAt,
    bool? SslIsValid,
    double? Uptime24hPercent);

public sealed record DashboardIncidentItemDto(
    Guid Id,
    Guid MonitorEndpointId,
    string MonitorName,
    IncidentType Type,
    ErrorType ErrorType,
    string? Cause,
    DateTimeOffset StartedAt);

public sealed record DashboardOverviewDto(
    int TotalMonitors,
    int UpCount,
    int DegradedCount,
    int DownCount,
    int PausedCount,
    int UnknownCount,
    IReadOnlyList<DashboardIncidentItemDto> ActiveIncidents,
    IReadOnlyList<DashboardMonitorItemDto> Monitors,
    DateTimeOffset GeneratedAtUtc);

public sealed record LatencyPointDto(
    DateTimeOffset CheckedAtUtc,
    int LatencyMs,
    bool IsSuccess);

public interface IDashboardQueryService
{
    Task<DashboardOverviewDto> GetOverviewAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<LatencyPointDto>> GetRecentHistoryAsync(
        Guid monitorEndpointId,
        int maxPoints,
        CancellationToken cancellationToken);
}
