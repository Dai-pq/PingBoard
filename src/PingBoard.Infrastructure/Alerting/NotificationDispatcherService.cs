using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Persistence;

namespace PingBoard.Infrastructure.Alerting;

/// <summary>
/// Reliable transactional Outbox dispatcher:
/// - Polls Pending notifications every 5s.
/// - Recovers stuck Sending rows older than 2 minutes on startup and every 1 minute.
/// - Preserves strict per-(AlertChannelId, MonitorEndpointId) delivery order.
/// - Retries up to 3 times (4 total attempts: 15s -> 60s -> 300s) with 429 Retry-After support.
/// </summary>
public sealed class NotificationDispatcherService : BackgroundService
{
    public const int MaxAttempts = 4;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StuckSendingThreshold = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RecoveryCheckInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(60),
        TimeSpan.FromSeconds(300),
    ];

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly Dictionary<AlertChannelType, IAlertSender> _senders;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NotificationDispatcherService> _logger;

    public NotificationDispatcherService(
        IServiceScopeFactory scopeFactory,
        IEnumerable<IAlertSender> senders,
        TimeProvider timeProvider,
        ILogger<NotificationDispatcherService> logger)
    {
        _scopeFactory = scopeFactory;
        _senders = senders.ToDictionary(s => s.ChannelType);
        _timeProvider = timeProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("NotificationDispatcherService started (poll=5s, maxAttempts={Max}).", MaxAttempts);
        var lastRecoveryUtc = DateTimeOffset.MinValue;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var now = _timeProvider.GetUtcNow();
                if (now - lastRecoveryUtc >= RecoveryCheckInterval)
                {
                    await RecoverStuckSendingAsync(stoppingToken);
                    lastRecoveryUtc = now;
                }

                await ProcessPendingBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in NotificationDispatcherService sweep.");
            }

            try
            {
                await Task.Delay(PollInterval, _timeProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    internal async Task<int> RecoverStuckSendingAsync(CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        var cutoff = now - StuckSendingThreshold;

        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();

        var stuck = await dbContext.Notifications
            .Where(n => n.Status == NotificationStatus.Sending && n.UpdatedAt <= cutoff)
            .ToListAsync(cancellationToken);

        if (stuck.Count == 0)
        {
            return 0;
        }

        foreach (var item in stuck)
        {
            item.Status = NotificationStatus.Pending;
            item.NextRetryAt = now;
            item.UpdatedAt = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        _logger.LogWarning("Recovered {Count} stuck Sending notifications back to Pending.", stuck.Count);
        return stuck.Count;
    }

    internal async Task<int> ProcessPendingBatchAsync(CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();

        var dueNotifications = await dbContext.Notifications
            .Include(n => n.AlertChannel)
            .Where(n => n.Status == NotificationStatus.Pending && n.NextRetryAt <= now)
            .OrderBy(n => n.CreatedAt)
            .ThenBy(n => n.Id)
            .Take(50)
            .ToListAsync(cancellationToken);

        if (dueNotifications.Count == 0)
        {
            return 0;
        }

        var blockedPairs = new HashSet<(Guid ChannelId, Guid EndpointId)>();
        var processed = 0;

        foreach (var notification in dueNotifications)
        {
            if (await IsBlockedByOlderNotificationAsync(dbContext, notification, blockedPairs, cancellationToken))
            {
                continue;
            }

            await DispatchSingleAsync(dbContext, notification, blockedPairs, cancellationToken);
            processed++;
        }

        return processed;
    }

    private static async Task<bool> IsBlockedByOlderNotificationAsync(
        PingBoardDbContext dbContext,
        Notification notification,
        HashSet<(Guid ChannelId, Guid EndpointId)> blockedPairs,
        CancellationToken cancellationToken)
    {
        if (!notification.MonitorEndpointId.HasValue)
        {
            return false; // Test alerts are never blocked by endpoint ordering
        }

        var pair = (notification.AlertChannelId, notification.MonitorEndpointId.Value);
        if (blockedPairs.Contains(pair))
        {
            return true;
        }

        var hasOlderIncomplete = await dbContext.Notifications
            .AsNoTracking()
            .AnyAsync(
                other => other.AlertChannelId == notification.AlertChannelId
                    && other.MonitorEndpointId == notification.MonitorEndpointId
                    && (other.Status == NotificationStatus.Pending || other.Status == NotificationStatus.Sending)
                    && (other.CreatedAt < notification.CreatedAt
                        || (other.CreatedAt == notification.CreatedAt && other.Id < notification.Id)),
                cancellationToken);

        if (hasOlderIncomplete)
        {
            blockedPairs.Add(pair);
            return true;
        }

        return false;
    }

    private async Task DispatchSingleAsync(
        PingBoardDbContext dbContext,
        Notification notification,
        HashSet<(Guid ChannelId, Guid EndpointId)> blockedPairs,
        CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        notification.Status = NotificationStatus.Sending;
        notification.UpdatedAt = now;
        await dbContext.SaveChangesAsync(cancellationToken);

        AlertSendResult result;
        if (notification.AlertChannel is not { IsEnabled: true } channel)
        {
            result = new AlertSendResult(false, "Alert channel is disabled or deleted.");
            MarkPermanentFailure(notification, result.ErrorMessage, _timeProvider.GetUtcNow());
            await dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        if (!_senders.TryGetValue(channel.Type, out var sender))
        {
            MarkPermanentFailure(notification, $"No alert sender registered for channel type {channel.Type}.", _timeProvider.GetUtcNow());
            await dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        result = await sender.SendAsync(channel, notification, cancellationToken);
        var finishedAt = _timeProvider.GetUtcNow();
        notification.Attempts++;
        notification.UpdatedAt = finishedAt;

        if (result.IsSuccess)
        {
            notification.Status = NotificationStatus.Sent;
            notification.SentAt = finishedAt;
            notification.LastError = null;
        }
        else if (notification.Attempts >= MaxAttempts)
        {
            notification.Status = NotificationStatus.Failed;
            notification.LastError = TruncateError(result.ErrorMessage);
        }
        else
        {
            var backoff = result.RetryAfter ?? RetryDelays[Math.Clamp(notification.Attempts - 1, 0, RetryDelays.Length - 1)];
            notification.Status = NotificationStatus.Pending;
            notification.NextRetryAt = finishedAt + backoff;
            notification.LastError = TruncateError(result.ErrorMessage);

            if (notification.MonitorEndpointId.HasValue)
            {
                blockedPairs.Add((notification.AlertChannelId, notification.MonitorEndpointId.Value));
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static void MarkPermanentFailure(Notification notification, string? error, DateTimeOffset now)
    {
        notification.Attempts++;
        notification.Status = NotificationStatus.Failed;
        notification.LastError = TruncateError(error);
        notification.UpdatedAt = now;
    }

    private static string? TruncateError(string? message)
        => message is null || message.Length <= 1000 ? message : message[..1000];
}
