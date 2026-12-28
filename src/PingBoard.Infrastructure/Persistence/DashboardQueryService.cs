using Microsoft.EntityFrameworkCore;
using PingBoard.Application.Features.Dashboard;
using PingBoard.Domain.Enums;

namespace PingBoard.Infrastructure.Persistence;

public sealed class DashboardQueryService(
    PingBoardDbContext dbContext,
    TimeProvider timeProvider) : IDashboardQueryService
{
    public async Task<DashboardOverviewDto> GetOverviewAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var cutoff24h = now.AddHours(-24);

        var endpoints = await dbContext.MonitorEndpoints
            .AsNoTracking()
            .Include(e => e.Runtime)
            .Where(e => !e.IsDeleted)
            .OrderBy(e => e.Name)
            .ToListAsync(cancellationToken);

        var stats24h = await dbContext.CheckResults
            .AsNoTracking()
            .Where(r => r.CheckedAt >= cutoff24h)
            .GroupBy(r => r.MonitorEndpointId)
            .Select(g => new UptimeSlice(
                g.Key,
                g.Count(),
                g.Count(x => !x.IsSuccess)))
            .ToDictionaryAsync(x => x.EndpointId, cancellationToken);

        var activeIncidents = await dbContext.Incidents
            .AsNoTracking()
            .Where(i => i.ResolvedAt == null && i.MonitorEndpoint != null && !i.MonitorEndpoint.IsDeleted)
            .OrderByDescending(i => i.StartedAt)
            .Select(i => new DashboardIncidentItemDto(
                i.Id,
                i.MonitorEndpointId,
                i.MonitorEndpoint!.Name,
                i.Type,
                i.ErrorType,
                i.Cause,
                i.StartedAt))
            .ToListAsync(cancellationToken);

        return BuildOverview(endpoints, stats24h, activeIncidents, now);
    }

    private static DashboardOverviewDto BuildOverview(
        List<Domain.Entities.MonitorEndpoint> endpoints,
        Dictionary<Guid, UptimeSlice> stats24h,
        List<DashboardIncidentItemDto> activeIncidents,
        DateTimeOffset now)
    {
        var monitorItems = new List<DashboardMonitorItemDto>(endpoints.Count);
        int up = 0, degraded = 0, down = 0, paused = 0, unknown = 0;

        foreach (var ep in endpoints)
        {
            var state = ep.IsPaused ? MonitorState.Paused : (ep.Runtime?.State ?? MonitorState.Unknown);
            switch (state)
            {
                case MonitorState.Up: up++; break;
                case MonitorState.Degraded: degraded++; break;
                case MonitorState.Down: down++; break;
                case MonitorState.Paused: paused++; break;
                default: unknown++; break;
            }

            double? uptime24h = stats24h.TryGetValue(ep.Id, out var stat) && stat.Total > 0
                ? Math.Round((stat.Total - stat.Failed) * 100.0 / stat.Total, 2, MidpointRounding.AwayFromZero)
                : null;

            monitorItems.Add(new DashboardMonitorItemDto(
                ep.Id,
                ep.Name,
                ep.Url,
                state,
                ep.IsPaused,
                ep.IsPublic,
                ep.Runtime?.LastLatencyMs,
                ep.Runtime?.LastStatusCode,
                ep.Runtime?.LastErrorType ?? ErrorType.None,
                ep.Runtime?.LastCheckedAt,
                ep.Runtime?.SslExpiresAt,
                ep.Runtime?.SslIsValid,
                uptime24h));
        }

        return new DashboardOverviewDto(
            endpoints.Count,
            up,
            degraded,
            down,
            paused,
            unknown,
            activeIncidents,
            monitorItems,
            now);
    }

    private sealed record UptimeSlice(Guid EndpointId, int Total, int Failed);

    public async Task<IReadOnlyList<LatencyPointDto>> GetRecentHistoryAsync(
        Guid monitorEndpointId,
        int maxPoints,
        CancellationToken cancellationToken)
    {
        var cutoff = timeProvider.GetUtcNow().AddHours(-24);
        var limit = Math.Clamp(maxPoints, 10, 300);

        var raw = await dbContext.CheckResults
            .AsNoTracking()
            .Where(r => r.MonitorEndpointId == monitorEndpointId && r.CheckedAt >= cutoff)
            .OrderBy(r => r.CheckedAt)
            .Select(r => new LatencyPointDto(r.CheckedAt, r.LatencyMs, r.IsSuccess))
            .ToListAsync(cancellationToken);

        return Downsample(raw, limit);
    }

    internal static IReadOnlyList<LatencyPointDto> Downsample(IReadOnlyList<LatencyPointDto> points, int maxPoints)
    {
        if (points.Count <= maxPoints)
        {
            return points;
        }

        var result = new List<LatencyPointDto>(maxPoints);
        var step = (double)(points.Count - 1) / (maxPoints - 1);
        for (var i = 0; i < maxPoints; i++)
        {
            var idx = (int)Math.Round(i * step, MidpointRounding.AwayFromZero);
            result.Add(points[Math.Min(idx, points.Count - 1)]);
        }

        return result;
    }
}
