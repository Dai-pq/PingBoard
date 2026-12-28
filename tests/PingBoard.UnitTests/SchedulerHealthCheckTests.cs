using AwesomeAssertions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using PingBoard.Application.Scheduling;
using PingBoard.Infrastructure.Monitoring;
using Xunit;

namespace PingBoard.UnitTests;

public sealed class SchedulerHealthCheckTests
{
    [Fact]
    public async Task CheckHealthAsync_WhenHeartbeatIsFresh_ReturnsHealthy()
    {
        var fakeTime = new FakeTimeProvider(new DateTimeOffset(2027, 1, 4, 8, 0, 0, TimeSpan.Zero));
        var heartbeat = new SchedulerHeartbeat(fakeTime);
        var options = Options.Create(new SchedulerOptions { HeartbeatStaleThresholdSeconds = 30 });
        var sut = new SchedulerHealthCheck(heartbeat, fakeTime, options);

        fakeTime.Advance(TimeSpan.FromSeconds(25));
        var result = await sut.CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenHeartbeatExceedsThreshold_ReturnsUnhealthy()
    {
        var fakeTime = new FakeTimeProvider(new DateTimeOffset(2027, 1, 4, 8, 0, 0, TimeSpan.Zero));
        var heartbeat = new SchedulerHeartbeat(fakeTime);
        var options = Options.Create(new SchedulerOptions { HeartbeatStaleThresholdSeconds = 30 });
        var sut = new SchedulerHealthCheck(heartbeat, fakeTime, options);

        fakeTime.Advance(TimeSpan.FromSeconds(31));
        var result = await sut.CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Unhealthy);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenHeartbeatRecovers_ReturnsHealthyAgain()
    {
        var fakeTime = new FakeTimeProvider(new DateTimeOffset(2027, 1, 4, 8, 0, 0, TimeSpan.Zero));
        var heartbeat = new SchedulerHeartbeat(fakeTime);
        var options = Options.Create(new SchedulerOptions { HeartbeatStaleThresholdSeconds = 30 });
        var sut = new SchedulerHealthCheck(heartbeat, fakeTime, options);

        fakeTime.Advance(TimeSpan.FromSeconds(45));
        heartbeat.RecordTick(fakeTime.GetUtcNow());

        var result = await sut.CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Healthy);
    }
}
