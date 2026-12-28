using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;

namespace PingBoard.Infrastructure.Monitoring;

public sealed class SchedulerHealthCheck(
    ISchedulerHeartbeat heartbeat,
    TimeProvider timeProvider,
    IOptions<SchedulerOptions> options) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var elapsed = now - heartbeat.LastTickUtc;
        var threshold = TimeSpan.FromSeconds(options.Value.HeartbeatStaleThresholdSeconds);

        var data = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["last_tick_utc"] = heartbeat.LastTickUtc.ToString("O"),
            ["elapsed_seconds"] = Math.Round(elapsed.TotalSeconds, 2),
        };

        if (elapsed > threshold)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy(
                $"Scheduler heartbeat stale for {elapsed.TotalSeconds:F1}s (threshold: {threshold.TotalSeconds:F0}s).",
                data: data));
        }

        return Task.FromResult(HealthCheckResult.Healthy("Scheduler heartbeat is active.", data));
    }
}
