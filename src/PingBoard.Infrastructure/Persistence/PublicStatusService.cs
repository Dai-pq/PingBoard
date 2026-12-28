using Microsoft.EntityFrameworkCore;
using PingBoard.Application.Features.PublicStatus;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Maintenance;

namespace PingBoard.Infrastructure.Persistence;

public sealed class PublicStatusService(
    PingBoardDbContext dbContext,
    TimeProvider timeProvider) : IPublicStatusService
{
    public async Task<PublicStatusPageDto> GetStatusAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var cutoff24h = now.AddHours(-24);
        var currentHourUtc = HourlyRollupService.TruncateToHour(now);
        var minHourUtc = HourlyRollupService.TruncateToHour(cutoff24h);

        var publicEndpoints = await dbContext.MonitorEndpoints
            .AsNoTracking()
            .Include(e => e.Runtime)
            .Where(e => e.IsPublic && !e.IsDeleted)
            .OrderBy(e => e.Name)
            .ToListAsync(cancellationToken);

        var ids = publicEndpoints.Select(e => e.Id).ToList();

        var hourlyAgg = ids.Count == 0
            ? []
            : await dbContext.HourlyStats
                .AsNoTracking()
                .Where(h => ids.Contains(h.MonitorEndpointId) && h.HourUtc >= minHourUtc && h.HourUtc < currentHourUtc)
                .GroupBy(h => h.MonitorEndpointId)
                .Select(g => new CountPair(g.Key, g.Sum(x => x.TotalCount), g.Sum(x => x.FailedCount)))
                .ToDictionaryAsync(x => x.Id, cancellationToken);

        var rawAgg = ids.Count == 0
            ? []
            : await dbContext.CheckResults
                .AsNoTracking()
                .Where(r => ids.Contains(r.MonitorEndpointId) && r.CheckedAt >= currentHourUtc)
                .GroupBy(r => r.MonitorEndpointId)
                .Select(g => new CountPair(g.Key, g.Count(), g.Count(x => !x.IsSuccess)))
                .ToDictionaryAsync(x => x.Id, cancellationToken);

        var activeIncidents = ids.Count == 0
            ? []
            : await dbContext.Incidents
                .AsNoTracking()
                .Where(i => ids.Contains(i.MonitorEndpointId) && i.ResolvedAt == null)
                .OrderByDescending(i => i.StartedAt)
                .Select(i => new PublicIncidentDto(i.MonitorEndpoint!.Name, i.Type, i.StartedAt))
                .ToListAsync(cancellationToken);

        return BuildResponse(publicEndpoints, hourlyAgg, rawAgg, activeIncidents, now);
    }

    private static PublicStatusPageDto BuildResponse(
        List<Domain.Entities.MonitorEndpoint> endpoints,
        Dictionary<Guid, CountPair> hourlyAgg,
        Dictionary<Guid, CountPair> rawAgg,
        List<PublicIncidentDto> activeIncidents,
        DateTimeOffset now)
    {
        var services = new List<PublicMonitorStatusDto>(endpoints.Count);
        var hasDown = false;
        var hasDegraded = false;

        foreach (var ep in endpoints)
        {
            var state = ep.IsPaused ? MonitorState.Paused : (ep.Runtime?.State ?? MonitorState.Unknown);
            if (state == MonitorState.Down)
            {
                hasDown = true;
            }
            else if (state == MonitorState.Degraded)
            {
                hasDegraded = true;
            }

            var total = (hourlyAgg.TryGetValue(ep.Id, out var h) ? h.Total : 0)
                + (rawAgg.TryGetValue(ep.Id, out var r) ? r.Total : 0);
            var failed = (h?.Failed ?? 0) + (r?.Failed ?? 0);

            double? uptime = total > 0
                ? Math.Round((total - failed) * 100.0 / total, 2, MidpointRounding.AwayFromZero)
                : null;

            services.Add(new PublicMonitorStatusDto(ep.Name, state, uptime, ep.Runtime?.LastCheckedAt));
        }

        var overall = hasDown
            ? "Partial Outage"
            : hasDegraded
                ? "Degraded Performance"
                : "All Systems Operational";

        return new PublicStatusPageDto(overall, services, activeIncidents, now);
    }

    private sealed record CountPair(Guid Id, int Total, int Failed);
}
