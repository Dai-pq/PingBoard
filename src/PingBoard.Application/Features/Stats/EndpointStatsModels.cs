namespace PingBoard.Application.Features.Stats;

public sealed record WindowStatsDto(
    string Window,
    int TotalChecks,
    int FailedChecks,
    int DegradedChecks,
    double? UptimePercent,
    double? AvgLatencyMs,
    double? P95LatencyMs);

public sealed record EndpointStatsResponse(
    Guid MonitorEndpointId,
    WindowStatsDto Last24Hours,
    WindowStatsDto Last7Days,
    WindowStatsDto Last30Days,
    DateTimeOffset GeneratedAtUtc);

public interface IEndpointStatsService
{
    Task<EndpointStatsResponse?> GetStatsAsync(Guid monitorEndpointId, CancellationToken cancellationToken);
}
