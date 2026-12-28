using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;
using PingBoard.Domain.Entities;
using PingBoard.Infrastructure.Monitoring;
using Xunit;

namespace PingBoard.UnitTests.Monitoring;

public sealed class MonitorSchedulerEngineTests
{
    [Fact]
    public void SyncEndpoints_AppliesInitialJitterWithinInterval()
    {
        var start = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var fakeTime = new FakeTimeProvider(start);
        var jitterValues = new Queue<double>([0.25, 0.75]);
        using var engine = new MonitorSchedulerEngine(fakeTime, () => jitterValues.Dequeue());

        var ep1 = CreateEndpoint("API 1", intervalSeconds: 60);
        var ep2 = CreateEndpoint("API 2", intervalSeconds: 60);
        engine.SyncEndpoints([ep1, ep2], start);

        engine.PeekNextDueUtc().Should().Be(start.AddSeconds(15));

        engine.DequeueDueJobs(start.AddSeconds(14)).Should().BeEmpty();

        var firstBatch = engine.DequeueDueJobs(start.AddSeconds(15));
        firstBatch.Should().ContainSingle(j => j.MonitorEndpointId == ep1.Id && j.ScheduledAtUtc == start.AddSeconds(15));

        engine.PeekNextDueUtc().Should().Be(start.AddSeconds(45));
        var secondBatch = engine.DequeueDueJobs(start.AddSeconds(45));
        secondBatch.Should().ContainSingle(j => j.MonitorEndpointId == ep2.Id && j.ScheduledAtUtc == start.AddSeconds(45));
    }

    [Fact]
    public void RecordCheckOutcome_TriggersFastRetryUntilFailureThresholdReached()
    {
        var start = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var fakeTime = new FakeTimeProvider(start);
        using var engine = new MonitorSchedulerEngine(fakeTime, () => 0.0);

        var ep = CreateEndpoint("Flaky API", intervalSeconds: 60, retryIntervalSeconds: 15, failureThreshold: 3);
        engine.SyncEndpoints([ep], start);

        // Initial check runs at t=0 -> next scheduled at t+60
        engine.DequeueDueJobs(start).Should().HaveCount(1);
        engine.PeekNextDueUtc().Should().Be(start.AddSeconds(60));

        // Failure #1 at t=1 -> Fast-Retry pulls schedule to t+16 (1s + 15s)
        var pulledCloser = engine.RecordCheckOutcome(ep.Id, isSuccess: false, start.AddSeconds(1));
        pulledCloser.Should().BeTrue();
        engine.PeekNextDueUtc().Should().Be(start.AddSeconds(16));

        // Due at t=16 -> next auto-scheduled at t+31 (still Fast-Retry: consecutiveFailures == 1 < 3)
        engine.DequeueDueJobs(start.AddSeconds(16)).Should().HaveCount(1);
        engine.PeekNextDueUtc().Should().Be(start.AddSeconds(31));

        // Failure #2 at t=17 -> still in Fast-Retry (2 < 3), pulls to t+32? Already 31 <= 32, keeps 31
        engine.RecordCheckOutcome(ep.Id, isSuccess: false, start.AddSeconds(17)).Should().BeFalse();

        // Failure #3 at t=31 -> reached FailureThreshold (3), next check goes back to full 60s interval
        engine.DequeueDueJobs(start.AddSeconds(31)).Should().HaveCount(1);
        engine.RecordCheckOutcome(ep.Id, isSuccess: false, start.AddSeconds(31)).Should().BeFalse();

        // Advance to t=46 (the previously queued fast-retry before failure #3 arrived) -> now 3 failures, next is +60s
        engine.DequeueDueJobs(start.AddSeconds(46)).Should().HaveCount(1);
        engine.PeekNextDueUtc().Should().Be(start.AddSeconds(106));

        // Recovery resets failure streak
        engine.RecordCheckOutcome(ep.Id, isSuccess: true, start.AddSeconds(47));
        engine.RecordCheckOutcome(ep.Id, isSuccess: false, start.AddSeconds(48)).Should().BeTrue();
        engine.PeekNextDueUtc().Should().Be(start.AddSeconds(63));
    }

    [Fact]
    public void SyncEndpoints_RemovesPausedOrDeletedEndpoints()
    {
        var start = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var fakeTime = new FakeTimeProvider(start);
        using var engine = new MonitorSchedulerEngine(fakeTime, () => 0.0);

        var ep1 = CreateEndpoint("API 1");
        var ep2 = CreateEndpoint("API 2");
        engine.SyncEndpoints([ep1, ep2], start);

        engine.TryGetEndpoint(ep1.Id, out _).Should().BeTrue();
        engine.TryGetEndpoint(ep2.Id, out _).Should().BeTrue();

        // Remove ep2
        engine.SyncEndpoints([ep1], start.AddSeconds(5));

        engine.TryGetEndpoint(ep2.Id, out _).Should().BeFalse();
        var jobs = engine.DequeueDueJobs(start.AddSeconds(5));
        jobs.Should().ContainSingle(j => j.MonitorEndpointId == ep1.Id);
    }

    private static MonitorEndpoint CreateEndpoint(
        string name,
        int intervalSeconds = 60,
        int retryIntervalSeconds = 15,
        int failureThreshold = 3)
        => new()
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            Url = "https://example.com/health",
            IntervalSeconds = intervalSeconds,
            RetryIntervalSeconds = retryIntervalSeconds,
            FailureThreshold = failureThreshold,
            TimeoutSeconds = 10,
        };
}
