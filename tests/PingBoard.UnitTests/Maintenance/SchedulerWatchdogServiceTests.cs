using AwesomeAssertions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;
using PingBoard.Infrastructure.Maintenance;
using Xunit;

namespace PingBoard.UnitTests.Maintenance;

public sealed class SchedulerWatchdogServiceTests
{
    [Fact]
    public async Task CheckAndTriggerRestartIfStalledAsync_HealthyHeartbeat_DoesNotStopHost()
    {
        var start = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var fakeTime = new FakeTimeProvider(start);
        var heartbeat = Substitute.For<ISchedulerHeartbeat>();
        heartbeat.LastTickUtc.Returns(start.AddSeconds(-30));

        var lifetime = Substitute.For<IHostApplicationLifetime>();
        var hardExitCalled = false;

        using var watchdog = new SchedulerWatchdogService(
            heartbeat,
            lifetime,
            fakeTime,
            Options.Create(new SchedulerOptions { WatchdogRestartThresholdSeconds = 60 }),
            NullLogger<SchedulerWatchdogService>.Instance,
            _ => hardExitCalled = true);

        var triggered = await watchdog.CheckAndTriggerRestartIfStalledAsync(CancellationToken.None);

        triggered.Should().BeFalse();
        lifetime.DidNotReceive().StopApplication();
        hardExitCalled.Should().BeFalse();
    }

    [Fact]
    public async Task CheckAndTriggerRestartIfStalledAsync_StalledBeyond60s_StopsApplicationAndFallsBackToHardExit()
    {
        var start = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var fakeTime = new FakeTimeProvider(start);
        var heartbeat = Substitute.For<ISchedulerHeartbeat>();
        heartbeat.LastTickUtc.Returns(start.AddSeconds(-75));

        var lifetime = Substitute.For<IHostApplicationLifetime>();
        int? exitCode = null;

        using var watchdog = new SchedulerWatchdogService(
            heartbeat,
            lifetime,
            fakeTime,
            Options.Create(new SchedulerOptions { WatchdogRestartThresholdSeconds = 60 }),
            NullLogger<SchedulerWatchdogService>.Instance,
            code => exitCode = code);

        var task = watchdog.CheckAndTriggerRestartIfStalledAsync(CancellationToken.None);
        fakeTime.Advance(TimeSpan.FromSeconds(10));
        var triggered = await task;

        // Reset process exit code after verifying test behavior
        Environment.ExitCode = 0;

        triggered.Should().BeTrue();
        lifetime.Received(1).StopApplication();
        exitCode.Should().Be(1);
    }
}
