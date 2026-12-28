using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;

namespace PingBoard.Infrastructure.Monitoring;

/// <summary>
/// Temporary Week 1-2 heartbeat ticker so /health/live and /health/ready stay healthy
/// until SchedulerService takes ownership of heartbeats in Week 3.
/// </summary>
public sealed class BootstrapHeartbeatService(
    ISchedulerHeartbeat heartbeat,
    TimeProvider timeProvider,
    IOptions<SchedulerOptions> options) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        heartbeat.RecordTick(timeProvider.GetUtcNow());

        using var timer = new PeriodicTimer(
            TimeSpan.FromSeconds(Math.Max(1, options.Value.HeartbeatIntervalSeconds)),
            timeProvider);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            heartbeat.RecordTick(timeProvider.GetUtcNow());
        }
    }
}
