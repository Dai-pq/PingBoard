using Microsoft.EntityFrameworkCore;
using PingBoard.Application.Features.Stats;
using PingBoard.Domain.Services;
using PingBoard.Infrastructure.Maintenance;

namespace PingBoard.Infrastructure.Persistence;

public sealed class EndpointStatsService(
    PingBoardDbContext dbContext,
    TimeProvider timeProvider) : IEndpointStatsService
{
    public async Task<EndpointStatsResponse?> GetStatsAsync(Guid monitorEndpointId, CancellationToken cancellationToken)
    {
        var endpoint = await dbContext.MonitorEndpoints
            .AsNoTracking()
            .Where(e => e.Id == monitorEndpointId && !e.IsDeleted)
            .Select(e => new { e.Id, e.LatencyThresholdMs })
            .SingleOrDefaultAsync(cancellationToken);

        if (endpoint is null)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        var currentHourUtc = HourlyRollupService.TruncateToHour(now);
        var cutoff30d = now.AddDays(-30);

        var hourlyRows = await dbContext.HourlyStats
            .AsNoTracking()
            .Where(h => h.MonitorEndpointId == monitorEndpointId
                && h.HourUtc >= HourlyRollupService.TruncateToHour(cutoff30d)
                && h.HourUtc < currentHourUtc)
            .ToListAsync(cancellationToken);

        var currentHourChecks = await dbContext.CheckResults
            .AsNoTracking()
            .Where(r => r.MonitorEndpointId == monitorEndpointId && r.CheckedAt >= currentHourUtc)
            .Select(r => new RawCheckPoint(r.IsSuccess, r.LatencyMs))
            .ToListAsync(cancellationToken);

        return new EndpointStatsResponse(
            monitorEndpointId,
            ComputeWindow("24h", now.AddHours(-24), hourlyRows, currentHourChecks, endpoint.LatencyThresholdMs),
            ComputeWindow("7d", now.AddDays(-7), hourlyRows, currentHourChecks, endpoint.LatencyThresholdMs),
            ComputeWindow("30d", cutoff30d, hourlyRows, currentHourChecks, endpoint.LatencyThresholdMs),
            now);
    }

    private static WindowStatsDto ComputeWindow(
        string windowName,
        DateTimeOffset fromUtc,
        List<Domain.Entities.HourlyStat> hourlyRows,
        List<RawCheckPoint> currentHourChecks,
        int? latencyThresholdMs)
    {
        var minHour = HourlyRollupService.TruncateToHour(fromUtc);
        var total = 0;
        var failed = 0;
        var degraded = 0;
        long sumLatency = 0;
        var bucketArrays = new List<int[]>();

        foreach (var row in hourlyRows)
        {
            if (row.HourUtc < minHour)
            {
                continue;
            }

            total += row.TotalCount;
            failed += row.FailedCount;
            degraded += row.DegradedCount;
            sumLatency += row.SumLatencyMs;
            bucketArrays.Add(row.LatencyBuckets);
        }

        var currentSuccessLatencies = new List<int>();
        foreach (var check in currentHourChecks)
        {
            total++;
            if (!check.IsSuccess)
            {
                failed++;
                continue;
            }

            sumLatency += check.LatencyMs;
            currentSuccessLatencies.Add(check.LatencyMs);
            if (latencyThresholdMs.HasValue && check.LatencyMs > latencyThresholdMs.Value)
            {
                degraded++;
            }
        }

        if (currentSuccessLatencies.Count > 0)
        {
            bucketArrays.Add(LatencyHistogramCalculator.BuildBuckets(currentSuccessLatencies));
        }

        var successCount = total - failed;
        double? uptime = total > 0
            ? Math.Round(successCount * 100.0 / total, 3, MidpointRounding.AwayFromZero)
            : null;
        double? avgLatency = successCount > 0
            ? Math.Round((double)sumLatency / successCount, 2, MidpointRounding.AwayFromZero)
            : null;
        var mergedBuckets = LatencyHistogramCalculator.MergeBuckets(bucketArrays);
        double? p95 = successCount > 0
            ? LatencyHistogramCalculator.ComputePercentile(mergedBuckets, 0.95)
            : null;

        return new WindowStatsDto(windowName, total, failed, degraded, uptime, avgLatency, p95);
    }

    private sealed record RawCheckPoint(bool IsSuccess, int LatencyMs);
}
