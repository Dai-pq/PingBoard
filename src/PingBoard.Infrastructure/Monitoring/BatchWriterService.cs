using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Persistence;

namespace PingBoard.Infrastructure.Monitoring;

/// <summary>
/// Single-threaded consumer reading <see cref="MonitoringChannels.Results"/> in batches
/// (up to 100 rows or every 2s), evaluating incidents with Canary Outage Guard,
/// and atomically persisting CheckResults, MonitorRuntime, Incidents, and Outbox Notifications.
/// </summary>
public sealed class BatchWriterService(
    IServiceScopeFactory scopeFactory,
    MonitoringChannels channels,
    CanaryOutageGuard canaryGuard,
    IMonitorEventPublisher eventPublisher,
    TimeProvider timeProvider,
    IOptions<SchedulerOptions> options,
    ILogger<BatchWriterService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var maxBatchSize = Math.Max(1, options.Value.BatchWriteSize);
        var flushInterval = TimeSpan.FromSeconds(Math.Max(1, options.Value.BatchWriteIntervalSeconds));
        var buffer = new List<CheckOutcome>(maxBatchSize);

        logger.LogInformation(
            "BatchWriterService started (batchSize={BatchSize}, interval={Interval}s).",
            maxBatchSize,
            flushInterval.TotalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            buffer.Clear();

            try
            {
                if (!await channels.Results.Reader.WaitToReadAsync(stoppingToken))
                {
                    break;
                }

                await CollectBatchAsync(buffer, maxBatchSize, flushInterval, stoppingToken);

                if (buffer.Count > 0)
                {
                    await ProcessBatchAsync(buffer, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "BatchWriterService failed persisting {Count} check outcomes.", buffer.Count);
                await Task.Delay(TimeSpan.FromSeconds(1), timeProvider, stoppingToken);
            }
        }
    }

    internal async Task ProcessBatchAsync(IReadOnlyList<CheckOutcome> batch, CancellationToken cancellationToken)
    {
        if (batch.Count == 0)
        {
            return;
        }

        var endpointIds = batch.Select(x => x.MonitorEndpointId).Distinct().ToList();

        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var endpoints = await dbContext.MonitorEndpoints
            .Include(e => e.Runtime)
            .Include(e => e.Channels)
                .ThenInclude(c => c.AlertChannel)
            .Where(e => endpointIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, cancellationToken);

        var openIncidents = await dbContext.Incidents
            .Where(i => endpointIds.Contains(i.MonitorEndpointId) && i.ResolvedAt == null)
            .ToDictionaryAsync(i => i.MonitorEndpointId, cancellationToken);

        var activeEndpointCount = await dbContext.MonitorEndpoints
            .AsNoTracking()
            .CountAsync(e => !e.IsDeleted && !e.IsPaused, cancellationToken);

        foreach (var outcome in batch)
        {
            if (!endpoints.TryGetValue(outcome.MonitorEndpointId, out var endpoint))
            {
                continue;
            }

            dbContext.CheckResults.Add(MapCheckResult(outcome));

            if (!endpoint.IsDeleted && !endpoint.IsPaused)
            {
                await EvaluateOutcomeAsync(dbContext, endpoint, openIncidents, outcome, activeEndpointCount, cancellationToken);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        eventPublisher.PublishMonitorsUpdated();
    }

    private static CheckResult MapCheckResult(CheckOutcome outcome) => new()
    {
        MonitorEndpointId = outcome.MonitorEndpointId,
        CheckedAt = outcome.CheckedAtUtc,
        IsSuccess = outcome.IsSuccess,
        StatusCode = outcome.StatusCode,
        LatencyMs = outcome.LatencyMs,
        ErrorType = outcome.ErrorType,
        ErrorMessage = outcome.ErrorMessage,
    };

    private async Task EvaluateOutcomeAsync(
        PingBoardDbContext dbContext,
        MonitorEndpoint endpoint,
        Dictionary<Guid, Incident> openIncidents,
        CheckOutcome outcome,
        int activeEndpointCount,
        CancellationToken cancellationToken)
    {
        var runtime = endpoint.Runtime;
        if (runtime is null)
        {
            runtime = new MonitorRuntime
            {
                MonitorEndpointId = endpoint.Id,
                State = MonitorState.Unknown,
                UpdatedAt = outcome.CheckedAtUtc,
            };
            endpoint.Runtime = runtime;
            dbContext.MonitorRuntimes.Add(runtime);
        }

        var suppressNewIncidents = await canaryGuard.EvaluateAsync(outcome, activeEndpointCount, cancellationToken);
        openIncidents.TryGetValue(endpoint.Id, out var currentOpen);

        var evaluation = IncidentEvaluator.Evaluate(endpoint, runtime, currentOpen, outcome, suppressNewIncidents);

        if (evaluation.ClosedIncident is not null)
        {
            openIncidents.Remove(endpoint.Id);
            if (evaluation.OpenedIncident is not null)
            {
                // Flush ResolvedAt before inserting new open incident to satisfy partial unique index
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        if (evaluation.OpenedIncident is not null)
        {
            dbContext.Incidents.Add(evaluation.OpenedIncident);
            openIncidents[endpoint.Id] = evaluation.OpenedIncident;
        }

        if (evaluation.Alert is not null)
        {
            EnqueueOutboxNotifications(dbContext, endpoint, evaluation.Alert);
        }
    }

    private static void EnqueueOutboxNotifications(
        PingBoardDbContext dbContext,
        MonitorEndpoint endpoint,
        IncidentAlertPayload alert)
    {
        var payloadJson = JsonSerializer.Serialize(alert);
        foreach (var link in endpoint.Channels)
        {
            if (link.AlertChannel is not { IsEnabled: true })
            {
                continue;
            }

            dbContext.Notifications.Add(new Notification
            {
                MonitorEndpointId = endpoint.Id,
                IncidentId = alert.IncidentId,
                AlertChannelId = link.AlertChannelId,
                Type = alert.NotificationType,
                Status = NotificationStatus.Pending,
                Attempts = 0,
                NextRetryAt = alert.OccurredAtUtc,
                PayloadJson = payloadJson,
                CreatedAt = alert.OccurredAtUtc,
                UpdatedAt = alert.OccurredAtUtc,
            });
        }
    }

    private async Task CollectBatchAsync(
        List<CheckOutcome> buffer,
        int maxBatchSize,
        TimeSpan flushInterval,
        CancellationToken stoppingToken)
    {
        while (buffer.Count < maxBatchSize && channels.Results.Reader.TryRead(out var immediate))
        {
            buffer.Add(immediate);
        }

        if (buffer.Count >= maxBatchSize)
        {
            return;
        }

        using var windowCts = new CancellationTokenSource(flushInterval, timeProvider);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, windowCts.Token);

        try
        {
            while (buffer.Count < maxBatchSize)
            {
                var next = await channels.Results.Reader.ReadAsync(linkedCts.Token);
                buffer.Add(next);
            }
        }
        catch (OperationCanceledException) when (windowCts.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
        {
            // Flush window elapsed
        }
    }
}
