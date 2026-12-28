using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using PingBoard.Domain.Entities;
using PingBoard.Infrastructure.Persistence;

namespace PingBoard.Infrastructure.Maintenance;

/// <summary>
/// Idempotent hourly aggregation job with watermark catch-up (<c>last_rollup_hour_utc</c>).
/// Computes clean latency metrics (<c>sum_latency_ms</c>, <c>avg_latency_ms</c>, <c>p95_latency_ms</c>,
/// and 14-bucket <c>width_bucket</c> histogram) strictly over successful checks (<c>is_success = true</c>).
/// </summary>
public sealed class HourlyRollupService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<HourlyRollupService> logger) : BackgroundService
{
    public const string WatermarkKey = "last_rollup_hour_utc";

    private const string UpsertHourlySql = """
        INSERT INTO hourly_stats (
            monitor_endpoint_id,
            hour_utc,
            total_count,
            failed_count,
            degraded_count,
            sum_latency_ms,
            avg_latency_ms,
            p95_latency_ms,
            latency_buckets
        )
        SELECT
            cr.monitor_endpoint_id,
            @hour_start AS hour_utc,
            COUNT(*)::integer AS total_count,
            COUNT(*) FILTER (WHERE NOT cr.is_success)::integer AS failed_count,
            COUNT(*) FILTER (WHERE cr.is_success AND me.latency_threshold_ms IS NOT NULL AND cr.latency_ms > me.latency_threshold_ms)::integer AS degraded_count,
            COALESCE(SUM(cr.latency_ms) FILTER (WHERE cr.is_success), 0)::bigint AS sum_latency_ms,
            COALESCE(AVG(cr.latency_ms) FILTER (WHERE cr.is_success), 0)::double precision AS avg_latency_ms,
            COALESCE(percentile_cont(0.95) WITHIN GROUP (ORDER BY cr.latency_ms) FILTER (WHERE cr.is_success), 0)::double precision AS p95_latency_ms,
            ARRAY[
                COUNT(*) FILTER (WHERE cr.is_success AND width_bucket(cr.latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000]) = 0),
                COUNT(*) FILTER (WHERE cr.is_success AND width_bucket(cr.latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000]) = 1),
                COUNT(*) FILTER (WHERE cr.is_success AND width_bucket(cr.latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000]) = 2),
                COUNT(*) FILTER (WHERE cr.is_success AND width_bucket(cr.latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000]) = 3),
                COUNT(*) FILTER (WHERE cr.is_success AND width_bucket(cr.latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000]) = 4),
                COUNT(*) FILTER (WHERE cr.is_success AND width_bucket(cr.latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000]) = 5),
                COUNT(*) FILTER (WHERE cr.is_success AND width_bucket(cr.latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000]) = 6),
                COUNT(*) FILTER (WHERE cr.is_success AND width_bucket(cr.latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000]) = 7),
                COUNT(*) FILTER (WHERE cr.is_success AND width_bucket(cr.latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000]) = 8),
                COUNT(*) FILTER (WHERE cr.is_success AND width_bucket(cr.latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000]) = 9),
                COUNT(*) FILTER (WHERE cr.is_success AND width_bucket(cr.latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000]) = 10),
                COUNT(*) FILTER (WHERE cr.is_success AND width_bucket(cr.latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000]) = 11),
                COUNT(*) FILTER (WHERE cr.is_success AND width_bucket(cr.latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000]) = 12),
                COUNT(*) FILTER (WHERE cr.is_success AND width_bucket(cr.latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000]) = 13)
            ]::integer[] AS latency_buckets
        FROM check_results cr
        INNER JOIN monitor_endpoints me ON me.id = cr.monitor_endpoint_id
        WHERE cr.checked_at >= @hour_start AND cr.checked_at < @hour_end
        GROUP BY cr.monitor_endpoint_id
        ON CONFLICT (monitor_endpoint_id, hour_utc)
        DO UPDATE SET
            total_count = EXCLUDED.total_count,
            failed_count = EXCLUDED.failed_count,
            degraded_count = EXCLUDED.degraded_count,
            sum_latency_ms = EXCLUDED.sum_latency_ms,
            avg_latency_ms = EXCLUDED.avg_latency_ms,
            p95_latency_ms = EXCLUDED.p95_latency_ms,
            latency_buckets = EXCLUDED.latency_buckets;
        """;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("HourlyRollupService started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var rolledHours = await RollupPendingHoursAsync(stoppingToken);
                if (rolledHours > 0)
                {
                    logger.LogInformation("HourlyRollupService completed catch-up for {Hours} hour(s).", rolledHours);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "HourlyRollupService failed during rollup sweep.");
            }

            var delay = ComputeDelayUntilNextMinuteTwo(timeProvider.GetUtcNow());
            try
            {
                await Task.Delay(delay, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    internal async Task<int> RollupPendingHoursAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var currentHourUtc = TruncateToHour(now);
        var lastCompletedHourUtc = currentHourUtc.AddHours(-1);

        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();

        var startHour = await DetermineStartHourAsync(dbContext, lastCompletedHourUtc, cancellationToken);
        if (startHour is null || startHour > lastCompletedHourUtc)
        {
            return 0;
        }

        var rolled = 0;
        for (var hour = startHour.Value; hour <= lastCompletedHourUtc; hour = hour.AddHours(1))
        {
            var hourEnd = hour.AddHours(1);
            await dbContext.Database.ExecuteSqlRawAsync(
                UpsertHourlySql,
                [
                    new NpgsqlParameter("hour_start", hour),
                    new NpgsqlParameter("hour_end", hourEnd),
                ],
                cancellationToken);

            await SaveWatermarkAsync(dbContext, hour, now, cancellationToken);
            rolled++;
        }

        return rolled;
    }

    private static async Task<DateTimeOffset?> DetermineStartHourAsync(
        PingBoardDbContext dbContext,
        DateTimeOffset lastCompletedHourUtc,
        CancellationToken cancellationToken)
    {
        var state = await dbContext.SystemStates
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Key == WatermarkKey, cancellationToken);

        if (state is not null
            && DateTimeOffset.TryParse(state.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var lastRolled))
        {
            return TruncateToHour(lastRolled).AddHours(1);
        }

        var earliest = await dbContext.CheckResults
            .AsNoTracking()
            .Where(r => r.CheckedAt < lastCompletedHourUtc.AddHours(1))
            .Select(r => (DateTimeOffset?)r.CheckedAt)
            .MinAsync(cancellationToken);

        return earliest.HasValue ? TruncateToHour(earliest.Value) : null;
    }

    private static async Task SaveWatermarkAsync(
        PingBoardDbContext dbContext,
        DateTimeOffset rolledHourUtc,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken)
    {
        var formatted = rolledHourUtc.ToString("O", CultureInfo.InvariantCulture);
        var existing = await dbContext.SystemStates.SingleOrDefaultAsync(s => s.Key == WatermarkKey, cancellationToken);
        if (existing is null)
        {
            dbContext.SystemStates.Add(new SystemState
            {
                Key = WatermarkKey,
                Value = formatted,
                UpdatedAt = updatedAtUtc,
            });
        }
        else
        {
            existing.Value = formatted;
            existing.UpdatedAt = updatedAtUtc;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    internal static DateTimeOffset TruncateToHour(DateTimeOffset utc)
        => new(utc.UtcDateTime.Year, utc.UtcDateTime.Month, utc.UtcDateTime.Day, utc.UtcDateTime.Hour, 0, 0, TimeSpan.Zero);

    private static TimeSpan ComputeDelayUntilNextMinuteTwo(DateTimeOffset nowUtc)
    {
        var nextRun = TruncateToHour(nowUtc).AddHours(1).AddMinutes(2);
        var delay = nextRun - nowUtc;
        return delay > TimeSpan.FromSeconds(10) ? delay : TimeSpan.FromMinutes(1);
    }
}
