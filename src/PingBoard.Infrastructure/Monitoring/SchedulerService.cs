using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;
using PingBoard.Infrastructure.Persistence;

namespace PingBoard.Infrastructure.Monitoring;

/// <summary>
/// Background scheduler owning the priority-queue loop, DB endpoint synchronization,
/// job dispatch into <see cref="MonitoringChannels.Jobs"/>, and scheduler heartbeat updates.
/// </summary>
public sealed class SchedulerService(
    IServiceScopeFactory scopeFactory,
    MonitorSchedulerEngine engine,
    MonitoringChannels channels,
    ISchedulerHeartbeat heartbeat,
    TimeProvider timeProvider,
    IOptions<SchedulerOptions> options,
    ILogger<SchedulerService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var heartbeatInterval = TimeSpan.FromSeconds(Math.Max(1, options.Value.HeartbeatIntervalSeconds));
        logger.LogInformation("SchedulerService started (heartbeat interval: {Seconds}s).", heartbeatInterval.TotalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var now = timeProvider.GetUtcNow();
                heartbeat.RecordTick(now);

                if (engine.ConsumeReloadRequest())
                {
                    await ReloadEndpointsAsync(now, stoppingToken);
                }

                var dueJobs = engine.DequeueDueJobs(timeProvider.GetUtcNow());
                foreach (var job in dueJobs)
                {
                    await channels.Jobs.Writer.WriteAsync(job, stoppingToken);
                }

                var delay = ComputeSleepDuration(heartbeatInterval);
                if (delay > TimeSpan.Zero)
                {
                    await engine.WaitForSignalAsync(delay, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unexpected error in SchedulerService loop; retrying in 2s.");
                await Task.Delay(TimeSpan.FromSeconds(2), timeProvider, stoppingToken);
            }
        }
    }

    private async Task ReloadEndpointsAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();

        var activeEndpoints = await dbContext.MonitorEndpoints
            .AsNoTracking()
            .Include(e => e.Runtime)
            .Where(e => !e.IsDeleted && !e.IsPaused)
            .ToListAsync(cancellationToken);

        engine.SyncEndpoints(activeEndpoints, nowUtc);
        logger.LogDebug("Synchronized {Count} active monitor endpoints into scheduler.", activeEndpoints.Count);
    }

    private TimeSpan ComputeSleepDuration(TimeSpan maxSleep)
    {
        var nextDue = engine.PeekNextDueUtc();
        if (nextDue is null)
        {
            return maxSleep;
        }

        var remaining = nextDue.Value - timeProvider.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        return remaining < maxSleep ? remaining : maxSleep;
    }
}
