using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PingBoard.Application.Features.Stats;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Maintenance;
using PingBoard.Infrastructure.Persistence;
using Xunit;

namespace PingBoard.IntegrationTests;

[Collection("Integration")]
public sealed class RollupAndRetentionIntegrationTests(PingBoardWebApplicationFactory factory)
{
    [Fact]
    public async Task HourlyRollupAndStats_AggregateOnlySuccessfulLatencies_AndRetentionPurgesExpiredRows()
    {
        var baseNow = new DateTimeOffset(2026, 12, 28, 15, 30, 0, TimeSpan.Zero);
        var prevHour = new DateTimeOffset(2026, 12, 28, 14, 0, 0, TimeSpan.Zero);
        var oldTime = baseNow.AddDays(-10);

        var endpointId = Guid.CreateVersion7();
        var deletedEndpointId = Guid.CreateVersion7();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();

            // Clear watermark so catch-up starts cleanly from our inserted check results
            await db.SystemStates.Where(s => s.Key == HourlyRollupService.WatermarkKey).ExecuteDeleteAsync();

            db.MonitorEndpoints.AddRange(
                new MonitorEndpoint
                {
                    Id = endpointId,
                    Name = "Rollup Test API",
                    Url = "https://example.com/rollup",
                    LatencyThresholdMs = 200,
                    CreatedAt = oldTime,
                    UpdatedAt = oldTime,
                },
                new MonitorEndpoint
                {
                    Id = deletedEndpointId,
                    Name = "Soft Deleted API",
                    Url = "https://example.com/deleted",
                    IsDeleted = true,
                    IsPaused = true,
                    DeletedAt = baseNow.AddHours(-48),
                    CreatedAt = oldTime,
                    UpdatedAt = oldTime,
                    Runtime = new MonitorRuntime { MonitorEndpointId = deletedEndpointId, State = MonitorState.Paused, UpdatedAt = oldTime },
                });

            // Previous hour: 2 successful checks (40ms, 260ms -> 1 degraded) + 1 failed timeout (10000ms MUST be excluded from latency!)
            db.CheckResults.AddRange(
                new CheckResult { MonitorEndpointId = endpointId, CheckedAt = prevHour.AddMinutes(10), IsSuccess = true, StatusCode = 200, LatencyMs = 40, ErrorType = ErrorType.None },
                new CheckResult { MonitorEndpointId = endpointId, CheckedAt = prevHour.AddMinutes(20), IsSuccess = true, StatusCode = 200, LatencyMs = 260, ErrorType = ErrorType.None },
                new CheckResult { MonitorEndpointId = endpointId, CheckedAt = prevHour.AddMinutes(30), IsSuccess = false, StatusCode = null, LatencyMs = 10000, ErrorType = ErrorType.Timeout },
                // Current hour: 1 fast success (60ms)
                new CheckResult { MonitorEndpointId = endpointId, CheckedAt = baseNow.AddMinutes(-5), IsSuccess = true, StatusCode = 200, LatencyMs = 60, ErrorType = ErrorType.None },
                new CheckResult { MonitorEndpointId = deletedEndpointId, CheckedAt = prevHour.AddMinutes(5), IsSuccess = true, StatusCode = 200, LatencyMs = 50, ErrorType = ErrorType.None });

            await db.SaveChangesAsync();
        }

        var fakeTime = new FakeTimeProvider(baseNow);
        var scopeFactory = factory.Services.GetRequiredService<IServiceScopeFactory>();

        // 1. Run HourlyRollupService (watermark catch-up + idempotency check)
        using var rollupService = new HourlyRollupService(scopeFactory, fakeTime, NullLogger<HourlyRollupService>.Instance);
        var rolled = await rollupService.RollupPendingHoursAsync(CancellationToken.None);
        rolled.Should().BeGreaterThanOrEqualTo(1);

        // Re-running immediately should be idempotent (0 additional hours)
        var secondRun = await rollupService.RollupPendingHoursAsync(CancellationToken.None);
        secondRun.Should().Be(0);

        await using (var verifyScope = factory.Services.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            var stat = await db.HourlyStats.AsNoTracking()
                .SingleAsync(h => h.MonitorEndpointId == endpointId && h.HourUtc == prevHour);

            stat.TotalCount.Should().Be(3);
            stat.FailedCount.Should().Be(1);
            stat.DegradedCount.Should().Be(1);
            // ONLY successful latencies (40 + 260 = 300), NOT 10000ms timeout!
            stat.SumLatencyMs.Should().Be(300);
            stat.AvgLatencyMs.Should().Be(150);
            stat.LatencyBuckets.Should().HaveCount(14);
            stat.LatencyBuckets.Sum().Should().Be(2);

            // Verify EndpointStatsService combines HourlyStat + current hour raw CheckResult
            var statsService = new EndpointStatsService(db, fakeTime);
            var stats = await statsService.GetStatsAsync(endpointId, CancellationToken.None);
            stats.Should().NotBeNull();
            stats!.Last24Hours.TotalChecks.Should().Be(4);
            stats.Last24Hours.FailedChecks.Should().Be(1);
            stats.Last24Hours.UptimePercent.Should().Be(75.0);
            // Weighted avg across 3 successful checks: (40 + 260 + 60) / 3 = 120ms
            stats.Last24Hours.AvgLatencyMs.Should().Be(120.0);
            stats.Last24Hours.P95LatencyMs.Should().BeGreaterThan(0);
        }

        // 2. Insert an expired > 7d check and run DataRetentionService -> deletes > 7d check results & purges > 24h soft-deleted endpoint
        await using (var oldScope = factory.Services.CreateAsyncScope())
        {
            var db = oldScope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            db.CheckResults.Add(new CheckResult
            {
                MonitorEndpointId = endpointId,
                CheckedAt = oldTime,
                IsSuccess = true,
                StatusCode = 200,
                LatencyMs = 50,
                ErrorType = ErrorType.None,
            });
            await db.SaveChangesAsync();
        }

        using var retentionService = new DataRetentionService(scopeFactory, fakeTime, NullLogger<DataRetentionService>.Instance);
        var retention = await retentionService.RunRetentionOnceAsync(CancellationToken.None);
        retention.DeletedCheckResults.Should().BeGreaterThanOrEqualTo(1);
        retention.PurgedSoftDeletedEndpoints.Should().BeGreaterThanOrEqualTo(1);

        await using (var afterRetention = factory.Services.CreateAsyncScope())
        {
            var db = afterRetention.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            var softDeletedStillExists = await db.MonitorEndpoints.AnyAsync(e => e.Id == deletedEndpointId);
            softDeletedStillExists.Should().BeFalse();

            var oldCheckStillExists = await db.CheckResults.AnyAsync(r => r.MonitorEndpointId == endpointId && r.CheckedAt == oldTime);
            oldCheckStillExists.Should().BeFalse();
        }
    }
}
