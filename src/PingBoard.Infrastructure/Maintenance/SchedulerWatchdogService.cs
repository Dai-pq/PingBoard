using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;

namespace PingBoard.Infrastructure.Maintenance;

/// <summary>
/// Self-healing watchdog checking <see cref="ISchedulerHeartbeat"/> every 15s.
/// If stalled longer than <see cref="SchedulerOptions.WatchdogRestartThresholdSeconds"/> (default 60s),
/// initiates graceful shutdown with exit code 1 (plus a 10s hard-exit fallback) so Docker restarts the container.
/// </summary>
public sealed class SchedulerWatchdogService : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan HardExitGracePeriod = TimeSpan.FromSeconds(10);

    private readonly ISchedulerHeartbeat _heartbeat;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly TimeProvider _timeProvider;
    private readonly IOptions<SchedulerOptions> _options;
    private readonly ILogger<SchedulerWatchdogService> _logger;
    private readonly Action<int> _hardExit;

    public SchedulerWatchdogService(
        ISchedulerHeartbeat heartbeat,
        IHostApplicationLifetime lifetime,
        TimeProvider timeProvider,
        IOptions<SchedulerOptions> options,
        ILogger<SchedulerWatchdogService> logger)
        : this(heartbeat, lifetime, timeProvider, options, logger, Environment.Exit)
    {
    }

    internal SchedulerWatchdogService(
        ISchedulerHeartbeat heartbeat,
        IHostApplicationLifetime lifetime,
        TimeProvider timeProvider,
        IOptions<SchedulerOptions> options,
        ILogger<SchedulerWatchdogService> logger,
        Action<int> hardExit)
    {
        _heartbeat = heartbeat;
        _lifetime = lifetime;
        _timeProvider = timeProvider;
        _options = options;
        _logger = logger;
        _hardExit = hardExit;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CheckInterval, _timeProvider);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            if (await CheckAndTriggerRestartIfStalledAsync(stoppingToken))
            {
                break;
            }
        }
    }

    internal async Task<bool> CheckAndTriggerRestartIfStalledAsync(CancellationToken stoppingToken)
    {
        var threshold = TimeSpan.FromSeconds(Math.Max(15, _options.Value.WatchdogRestartThresholdSeconds));
        var age = _timeProvider.GetUtcNow() - _heartbeat.LastTickUtc;

        if (age <= threshold)
        {
            return false;
        }

        _logger.LogCritical(
            "Scheduler heartbeat stalled for {AgeSeconds:F1}s (threshold {ThresholdSeconds}s). Initiating container restart.",
            age.TotalSeconds,
            threshold.TotalSeconds);

        Environment.ExitCode = 1;
        _lifetime.StopApplication();

        try
        {
            await Task.Delay(HardExitGracePeriod, _timeProvider, stoppingToken);
            _hardExit(1);
        }
        catch (OperationCanceledException)
        {
            // Graceful host shutdown succeeded within grace period
        }

        return true;
    }
}
