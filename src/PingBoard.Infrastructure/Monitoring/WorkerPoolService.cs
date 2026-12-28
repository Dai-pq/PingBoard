using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;
using PingBoard.Domain.Enums;

namespace PingBoard.Infrastructure.Monitoring;

/// <summary>
/// Runs a configurable pool of async I/O workers consuming <see cref="MonitoringChannels.Jobs"/>,
/// enforcing per-endpoint In-Flight Guard, measuring scheduler lag, and publishing outcomes
/// to <see cref="MonitoringChannels.Results"/>.
/// </summary>
public sealed class WorkerPoolService : BackgroundService
{
    private readonly MonitoringChannels _channels;
    private readonly MonitorSchedulerEngine _schedulerEngine;
    private readonly Dictionary<MonitorType, IMonitorChecker> _checkers;
    private readonly MonitoringMetrics _metrics;
    private readonly TimeProvider _timeProvider;
    private readonly SchedulerOptions _options;
    private readonly ILogger<WorkerPoolService> _logger;
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _inFlight = new();

    public WorkerPoolService(
        MonitoringChannels channels,
        MonitorSchedulerEngine schedulerEngine,
        IEnumerable<IMonitorChecker> checkers,
        MonitoringMetrics metrics,
        TimeProvider timeProvider,
        IOptions<SchedulerOptions> options,
        ILogger<WorkerPoolService> logger)
    {
        _channels = channels;
        _schedulerEngine = schedulerEngine;
        _checkers = checkers.ToDictionary(c => c.SupportedType);
        _metrics = metrics;
        _timeProvider = timeProvider;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var workerCount = Math.Clamp(_options.WorkerCount, 1, 500);
        _logger.LogInformation("WorkerPoolService starting {WorkerCount} async workers.", workerCount);

        var workers = new Task[workerCount];
        for (var i = 0; i < workerCount; i++)
        {
            workers[i] = RunWorkerLoopAsync(stoppingToken);
        }

        await Task.WhenAll(workers);
    }

    internal async Task ProcessJobAsync(CheckJob job, CancellationToken cancellationToken)
    {
        var startedAtUtc = _timeProvider.GetUtcNow();
        if (!_inFlight.TryAdd(job.MonitorEndpointId, startedAtUtc))
        {
            _metrics.RecordSkippedInFlight();
            _logger.LogWarning(
                "Skipping scheduled check for monitor {MonitorId}: previous check is still in flight.",
                job.MonitorEndpointId);
            return;
        }

        _metrics.IncrementActiveWorkers();
        try
        {
            var lagMs = (startedAtUtc - job.ScheduledAtUtc).TotalMilliseconds;
            _metrics.RecordSchedulerLag(lagMs);

            if (!_schedulerEngine.TryGetEndpoint(job.MonitorEndpointId, out var endpoint) || endpoint is null)
            {
                return;
            }

            if (!_checkers.TryGetValue(endpoint.Type, out var checker))
            {
                _logger.LogWarning("No checker registered for monitor type {MonitorType}.", endpoint.Type);
                return;
            }

            var outcome = await checker.CheckAsync(endpoint, job.ScheduledAtUtc, cancellationToken);
            _metrics.RecordCheckOutcome(outcome.IsSuccess);
            _schedulerEngine.NotifyCheckCompleted(outcome.MonitorEndpointId, outcome.IsSuccess);
            await _channels.Results.Writer.WriteAsync(outcome, cancellationToken);
        }
        finally
        {
            _metrics.DecrementActiveWorkers();
            _inFlight.TryRemove(job.MonitorEndpointId, out _);
        }
    }

    private async Task RunWorkerLoopAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var job in _channels.Jobs.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await ProcessJobAsync(job, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unhandled error processing check job for monitor {MonitorId}.", job.MonitorEndpointId);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown
        }
    }
}
