using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using PingBoard.Infrastructure.Persistence;

namespace PingBoard.Infrastructure.Maintenance;

public sealed record RetentionRunSummary(
    int DeletedCheckResults,
    int DeletedHourlyStats,
    int DeletedNotifications,
    int PurgedSoftDeletedEndpoints);

/// <summary>
/// Scheduled daily retention &amp; soft-delete garbage collector running at 03:00 local (<c>TZ</c>).
/// Deletes old rows in 10,000-row batches with 200ms pauses using PostgreSQL index-aligned SQL
/// (<c>ORDER BY checked_at, id LIMIT 10000</c>) to avoid table bloat and lock spikes.
/// </summary>
public sealed class DataRetentionService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<DataRetentionService> logger) : BackgroundService
{
    private const int BatchSize = 10_000;
    private static readonly TimeSpan BatchPause = TimeSpan.FromMilliseconds(200);

    private const string DeleteCheckResultsBatchSql = """
        DELETE FROM check_results
        WHERE id IN (
            SELECT id FROM check_results
            WHERE checked_at < @cutoff
            ORDER BY checked_at, id
            LIMIT @limit
        );
        """;

    private const string DeleteHourlyStatsBatchSql = """
        DELETE FROM hourly_stats
        WHERE id IN (
            SELECT id FROM hourly_stats
            WHERE hour_utc < @cutoff
            ORDER BY hour_utc, id
            LIMIT @limit
        );
        """;

    private const string DeleteNotificationsBatchSql = """
        DELETE FROM notifications
        WHERE id IN (
            SELECT id FROM notifications
            WHERE status IN ('Sent', 'Failed') AND updated_at < @cutoff
            ORDER BY updated_at, id
            LIMIT @limit
        );
        """;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("DataRetentionService started (daily schedule: 03:00 {TimeZone}).", TimeZoneInfo.Local.Id);

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = ComputeDelayUntilNextThreeAm(timeProvider.GetUtcNow(), TimeZoneInfo.Local);
            try
            {
                await Task.Delay(delay, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                var summary = await RunRetentionOnceAsync(stoppingToken);
                logger.LogInformation(
                    "DataRetentionService completed: checkResults={CheckResults}, hourlyStats={HourlyStats}, notifications={Notifications}, purgedEndpoints={Endpoints}.",
                    summary.DeletedCheckResults,
                    summary.DeletedHourlyStats,
                    summary.DeletedNotifications,
                    summary.PurgedSoftDeletedEndpoints);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "DataRetentionService failed.");
            }
        }
    }

    internal async Task<RetentionRunSummary> RunRetentionOnceAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();

        var deletedChecks = await ExecuteBatchedDeleteAsync(dbContext, DeleteCheckResultsBatchSql, now.AddDays(-7), cancellationToken);
        var deletedStats = await ExecuteBatchedDeleteAsync(dbContext, DeleteHourlyStatsBatchSql, now.AddDays(-90), cancellationToken);
        var deletedNotifs = await ExecuteBatchedDeleteAsync(dbContext, DeleteNotificationsBatchSql, now.AddDays(-30), cancellationToken);
        var purgedEndpoints = await PurgeSoftDeletedEndpointsAsync(dbContext, now.AddHours(-24), cancellationToken);

        return new RetentionRunSummary(deletedChecks, deletedStats, deletedNotifs, purgedEndpoints);
    }

    private async Task<int> ExecuteBatchedDeleteAsync(
        PingBoardDbContext dbContext,
        string sql,
        DateTimeOffset cutoff,
        CancellationToken cancellationToken)
    {
        var totalDeleted = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            var affected = await dbContext.Database.ExecuteSqlRawAsync(
                sql,
                [
                    new NpgsqlParameter("cutoff", cutoff),
                    new NpgsqlParameter("limit", BatchSize),
                ],
                cancellationToken);

            totalDeleted += affected;
            if (affected < BatchSize)
            {
                break;
            }

            await Task.Delay(BatchPause, timeProvider, cancellationToken);
        }

        return totalDeleted;
    }

    private async Task<int> PurgeSoftDeletedEndpointsAsync(
        PingBoardDbContext dbContext,
        DateTimeOffset deletedBeforeUtc,
        CancellationToken cancellationToken)
    {
        var targetIds = await dbContext.MonitorEndpoints
            .AsNoTracking()
            .Where(e => e.IsDeleted && e.DeletedAt != null && e.DeletedAt < deletedBeforeUtc)
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);

        var purged = 0;
        foreach (var endpointId in targetIds)
        {
            await DeleteChildTableInBatchesAsync(dbContext, "notifications", endpointId, cancellationToken);
            await DeleteChildTableInBatchesAsync(dbContext, "check_results", endpointId, cancellationToken);
            await DeleteChildTableInBatchesAsync(dbContext, "hourly_stats", endpointId, cancellationToken);

            await dbContext.Incidents.Where(i => i.MonitorEndpointId == endpointId).ExecuteDeleteAsync(cancellationToken);
            await dbContext.MonitorEndpointChannels.Where(c => c.MonitorEndpointId == endpointId).ExecuteDeleteAsync(cancellationToken);
            await dbContext.MonitorRuntimes.Where(r => r.MonitorEndpointId == endpointId).ExecuteDeleteAsync(cancellationToken);
            await dbContext.MonitorEndpoints.Where(e => e.Id == endpointId).ExecuteDeleteAsync(cancellationToken);
            purged++;
        }

        return purged;
    }

    private async Task DeleteChildTableInBatchesAsync(
        PingBoardDbContext dbContext,
        string tableName,
        Guid endpointId,
        CancellationToken cancellationToken)
    {
        var sql = tableName switch
        {
            "notifications" => "DELETE FROM notifications WHERE id IN (SELECT id FROM notifications WHERE monitor_endpoint_id = @id LIMIT @limit);",
            "check_results" => "DELETE FROM check_results WHERE id IN (SELECT id FROM check_results WHERE monitor_endpoint_id = @id LIMIT @limit);",
            "hourly_stats" => "DELETE FROM hourly_stats WHERE id IN (SELECT id FROM hourly_stats WHERE monitor_endpoint_id = @id LIMIT @limit);",
            _ => throw new ArgumentOutOfRangeException(nameof(tableName)),
        };

        while (!cancellationToken.IsCancellationRequested)
        {
            var affected = await dbContext.Database.ExecuteSqlRawAsync(
                sql,
                [
                    new NpgsqlParameter("id", endpointId),
                    new NpgsqlParameter("limit", BatchSize),
                ],
                cancellationToken);

            if (affected < BatchSize)
            {
                break;
            }

            await Task.Delay(BatchPause, timeProvider, cancellationToken);
        }
    }

    private static TimeSpan ComputeDelayUntilNextThreeAm(DateTimeOffset nowUtc, TimeZoneInfo tz)
    {
        var localNow = TimeZoneInfo.ConvertTime(nowUtc, tz);
        var nextLocalDate = localNow.Hour >= 3 ? localNow.Date.AddDays(1) : localNow.Date;
        var nextLocal = new DateTime(nextLocalDate.Year, nextLocalDate.Month, nextLocalDate.Day, 3, 0, 0, DateTimeKind.Unspecified);
        var nextUtc = TimeZoneInfo.ConvertTimeToUtc(nextLocal, tz);
        var delay = nextUtc - nowUtc.UtcDateTime;
        return delay > TimeSpan.FromSeconds(10) ? delay : TimeSpan.FromMinutes(1);
    }
}
