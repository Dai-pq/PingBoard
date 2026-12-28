using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Monitoring;
using PingBoard.Infrastructure.Persistence;
using Xunit;

namespace PingBoard.IntegrationTests;

[Collection("Integration")]
public sealed class BatchWriterIncidentIntegrationTests(PingBoardWebApplicationFactory factory)
{
    [Fact]
    public async Task ProcessBatchAsync_PersistsCheckResultsIncidentsAndOutboxAtomically()
    {
        var endpointId = Guid.CreateVersion7();
        var channelId = Guid.CreateVersion7();
        // Use a future timestamp so background NotificationDispatcherService does not dispatch test rows mid-assertion
        var now = DateTimeOffset.UtcNow.AddDays(10);

        await using (var setupScope = factory.Services.CreateAsyncScope())
        {
            var db = setupScope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            var channel = new AlertChannel
            {
                Id = channelId,
                Name = $"Telegram {Guid.NewGuid():N}",
                Type = AlertChannelType.Telegram,
                EncryptedConfig = "v1:dummy",
                IsEnabled = true,
                CreatedAt = now,
                UpdatedAt = now,
            };
            var endpoint = new MonitorEndpoint
            {
                Id = endpointId,
                Name = "Atomic Incident API",
                Url = "https://example.com/atomic",
                FailureThreshold = 2,
                SuccessThreshold = 2,
                DegradedThreshold = 2,
                LatencyThresholdMs = 300,
                CreatedAt = now,
                UpdatedAt = now,
                Runtime = new MonitorRuntime
                {
                    MonitorEndpointId = endpointId,
                    State = MonitorState.Up,
                    UpdatedAt = now,
                },
            };
            endpoint.Channels.Add(new MonitorEndpointChannel
            {
                MonitorEndpointId = endpointId,
                AlertChannelId = channelId,
            });

            db.AlertChannels.Add(channel);
            db.MonitorEndpoints.Add(endpoint);
            await db.SaveChangesAsync();
        }

        var scopeFactory = factory.Services.GetRequiredService<IServiceScopeFactory>();
        var channels = factory.Services.GetRequiredService<MonitoringChannels>();
        var eventPublisher = factory.Services.GetRequiredService<IMonitorEventPublisher>();
        var timeProvider = factory.Services.GetRequiredService<TimeProvider>();
        var canaryGuard = new CanaryOutageGuard(
            factory.Services.GetRequiredService<ICanaryProbe>(),
            timeProvider,
            Options.Create(new CanaryOptions { Enabled = false }),
            NullLogger<CanaryOutageGuard>.Instance);

        using var batchWriter = new BatchWriterService(
            scopeFactory,
            channels,
            canaryGuard,
            eventPublisher,
            timeProvider,
            Options.Create(new SchedulerOptions()),
            NullLogger<BatchWriterService>.Instance);

        // Batch 1: 2 slow checks (Degraded) followed by 2 failures (escalates Degraded -> Down in same batch!)
        await batchWriter.ProcessBatchAsync(
        [
            new CheckOutcome(endpointId, now, now, true, 200, 450, ErrorType.None, null),
            new CheckOutcome(endpointId, now.AddSeconds(1), now.AddSeconds(1), true, 200, 500, ErrorType.None, null),
            new CheckOutcome(endpointId, now.AddSeconds(2), now.AddSeconds(2), false, 503, 100, ErrorType.StatusMismatch, "HTTP 503"),
            new CheckOutcome(endpointId, now.AddSeconds(3), now.AddSeconds(3), false, 503, 100, ErrorType.StatusMismatch, "HTTP 503"),
        ], CancellationToken.None);

        // Batch 2: 2 fast successes -> resolves Down incident
        await batchWriter.ProcessBatchAsync(
        [
            new CheckOutcome(endpointId, now.AddSeconds(10), now.AddSeconds(10), true, 200, 50, ErrorType.None, null),
            new CheckOutcome(endpointId, now.AddSeconds(20), now.AddSeconds(20), true, 200, 45, ErrorType.None, null),
        ], CancellationToken.None);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<PingBoardDbContext>();

        var resultsCount = await verifyDb.CheckResults.CountAsync(r => r.MonitorEndpointId == endpointId);
        resultsCount.Should().Be(6);

        var runtime = await verifyDb.MonitorRuntimes.SingleAsync(r => r.MonitorEndpointId == endpointId);
        runtime.State.Should().Be(MonitorState.Up);
        runtime.LastStatusCode.Should().Be(200);

        var incidents = await verifyDb.Incidents
            .Where(i => i.MonitorEndpointId == endpointId)
            .OrderBy(i => i.StartedAt)
            .ToListAsync();
        incidents.Should().HaveCount(2);
        incidents[0].Type.Should().Be(IncidentType.Degraded);
        incidents[0].ResolvedAt.Should().NotBeNull();
        incidents[1].Type.Should().Be(IncidentType.Down);
        incidents[1].ResolvedAt.Should().NotBeNull();

        var notifications = await verifyDb.Notifications
            .Where(n => n.MonitorEndpointId == endpointId)
            .OrderBy(n => n.Id)
            .ToListAsync();
        notifications.Select(n => n.Type).Should().Equal(
            NotificationType.Degraded,
            NotificationType.Down,
            NotificationType.Up);
        notifications.Should().AllSatisfy(n => n.Status.Should().Be(NotificationStatus.Pending));
    }
}
