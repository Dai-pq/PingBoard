using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PingBoard.Application.Features.Alerts;
using PingBoard.Application.Features.Endpoints;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Alerting;
using PingBoard.Infrastructure.Persistence;
using Xunit;

namespace PingBoard.IntegrationTests;

[Collection("Integration")]
public sealed class OutboxDispatcherIntegrationTests(PingBoardWebApplicationFactory factory)
{
    [Fact]
    public async Task Dispatcher_PreservesStrictPerEndpointOrder_AndRecoversStuckSendingNotifications()
    {
        // Use a far-future virtual clock truncated to whole seconds (PostgreSQL timestamptz is microsecond precision)
        var rawStart = DateTimeOffset.UtcNow.AddDays(30);
        var start = new DateTimeOffset(rawStart.Year, rawStart.Month, rawStart.Day, rawStart.Hour, rawStart.Minute, rawStart.Second, TimeSpan.Zero);
        var fakeTime = new FakeTimeProvider(start);
        var endpointId = Guid.CreateVersion7();
        var channelId = Guid.CreateVersion7();

        long downNotifId;
        long upNotifId;
        long stuckNotifId;
        long testNotifId;

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            var channel = new AlertChannel
            {
                Id = channelId,
                Name = $"Order Channel {Guid.NewGuid():N}",
                Type = AlertChannelType.Telegram,
                EncryptedConfig = "v1:dummy",
                IsEnabled = true,
                CreatedAt = start,
                UpdatedAt = start,
            };
            var endpoint = new MonitorEndpoint
            {
                Id = endpointId,
                Name = "Order Test API",
                Url = "https://example.com/order",
                CreatedAt = start,
                UpdatedAt = start,
            };

            db.AlertChannels.Add(channel);
            db.MonitorEndpoints.Add(endpoint);
            await db.SaveChangesAsync();

            var downNotif = new Notification
            {
                MonitorEndpointId = endpointId,
                AlertChannelId = channelId,
                Type = NotificationType.Down,
                Status = NotificationStatus.Pending,
                NextRetryAt = start,
                PayloadJson = "{}",
                CreatedAt = start,
                UpdatedAt = start,
            };
            var upNotif = new Notification
            {
                MonitorEndpointId = endpointId,
                AlertChannelId = channelId,
                Type = NotificationType.Up,
                Status = NotificationStatus.Pending,
                NextRetryAt = start,
                PayloadJson = "{}",
                CreatedAt = start.AddSeconds(1),
                UpdatedAt = start.AddSeconds(1),
            };
            // Stuck in Sending for > 2 minutes before start -> should recover on RecoverStuckSendingAsync
            var stuckNotif = new Notification
            {
                MonitorEndpointId = null,
                AlertChannelId = channelId,
                Type = NotificationType.Test,
                Status = NotificationStatus.Sending,
                NextRetryAt = start.AddMinutes(-5),
                PayloadJson = "{}",
                CreatedAt = start.AddMinutes(-5),
                UpdatedAt = start.AddMinutes(-3),
            };

            db.Notifications.AddRange(downNotif, upNotif, stuckNotif);
            await db.SaveChangesAsync();
            downNotifId = downNotif.Id;
            upNotifId = upNotif.Id;
            stuckNotifId = stuckNotif.Id;

            var channelService = scope.ServiceProvider.GetRequiredService<IAlertChannelService>();
            var testRes = await channelService.EnqueueTestAlertAsync(channelId, CancellationToken.None);
            testRes.Status.Should().Be(OperationStatus.Success);
            testNotifId = testRes.Value;
        }

        // First attempt on Down fails with 429 Retry-After 20s; subsequent attempts succeed
        var deliveredIds = new List<(long Id, NotificationType Type)>();
        var downFailedOnce = false;
        var stubSender = new DelegateAlertSender(AlertChannelType.Telegram, (_, notif, _) =>
        {
            if (notif.Id == downNotifId && !downFailedOnce)
            {
                downFailedOnce = true;
                return Task.FromResult(new AlertSendResult(false, "429 Too Many Requests", RetryAfter: TimeSpan.FromSeconds(20)));
            }

            deliveredIds.Add((notif.Id, notif.Type));
            return Task.FromResult(new AlertSendResult(true));
        });

        using var dispatcher = new NotificationDispatcherService(
            factory.Services.GetRequiredService<IServiceScopeFactory>(),
            [stubSender],
            fakeTime,
            NullLogger<NotificationDispatcherService>.Instance);

        // 1. Recover stuck Sending row
        var recovered = await dispatcher.RecoverStuckSendingAsync(CancellationToken.None);
        recovered.Should().BeGreaterThanOrEqualTo(1);

        // 2. First sweep: Down fails (429 Retry-After 20s), Up MUST BE BLOCKED, stuck Test alert succeeds
        await dispatcher.ProcessPendingBatchAsync(CancellationToken.None);
        deliveredIds.Should().Contain(x => x.Id == stuckNotifId);
        deliveredIds.Should().NotContain(x => x.Id == upNotifId);

        // Verify Down's NextRetryAt respects Retry-After (20s)
        await using (var checkScope = factory.Services.CreateAsyncScope())
        {
            var db = checkScope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            var downRow = await db.Notifications.AsNoTracking().SingleAsync(n => n.Id == downNotifId);
            downRow.Status.Should().Be(NotificationStatus.Pending);
            downRow.Attempts.Should().Be(1);
            downRow.NextRetryAt.Should().Be(start.AddSeconds(20));

            var upRow = await db.Notifications.AsNoTracking().SingleAsync(n => n.Id == upNotifId);
            upRow.Status.Should().Be(NotificationStatus.Pending);
            upRow.Attempts.Should().Be(0);
        }

        // 3. Advance 10s (before Retry-After): Up MUST STILL BE BLOCKED
        fakeTime.Advance(TimeSpan.FromSeconds(10));
        await dispatcher.ProcessPendingBatchAsync(CancellationToken.None);
        deliveredIds.Should().NotContain(x => x.Id == upNotifId);

        // 4. Advance past Retry-After (+15s -> t+25s): Down succeeds first, then Up succeeds right after in exact order!
        fakeTime.Advance(TimeSpan.FromSeconds(15));
        await dispatcher.ProcessPendingBatchAsync(CancellationToken.None);

        var endpointDeliveries = deliveredIds
            .Where(x => x.Id == downNotifId || x.Id == upNotifId)
            .Select(x => x.Type)
            .ToList();
        endpointDeliveries.Should().Equal(NotificationType.Down, NotificationType.Up);

        // Verify Test alert row exists with null MonitorEndpointId & IncidentId
        await using (var finalScope = factory.Services.CreateAsyncScope())
        {
            var db = finalScope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            var testRow = await db.Notifications.AsNoTracking().SingleAsync(n => n.Id == testNotifId);
            testRow.MonitorEndpointId.Should().BeNull();
            testRow.IncidentId.Should().BeNull();
            testRow.Type.Should().Be(NotificationType.Test);
        }
    }

    private sealed class DelegateAlertSender(
        AlertChannelType channelType,
        Func<AlertChannel, Notification, CancellationToken, Task<AlertSendResult>> send) : IAlertSender
    {
        public AlertChannelType ChannelType { get; } = channelType;

        public Task<AlertSendResult> SendAsync(AlertChannel channel, Notification notification, CancellationToken cancellationToken)
            => send(channel, notification, cancellationToken);
    }
}
