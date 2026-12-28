using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Monitoring;
using Xunit;

namespace PingBoard.UnitTests.Monitoring;

public sealed class CanaryOutageGuardTests
{
    [Fact]
    public async Task EvaluateAsync_TriggersOutageWhenOverHalfEndpointsFailNetworkAndCanariesFail()
    {
        var start = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var fakeTime = new FakeTimeProvider(start);
        var probe = Substitute.For<ICanaryProbe>();
        probe.IsNetworkReachableAsync(Arg.Any<CancellationToken>()).Returns(false);

        var guard = new CanaryOutageGuard(
            probe,
            fakeTime,
            Options.Create(new CanaryOptions
            {
                Enabled = true,
                MinActiveEndpoints = 10,
                FailureRatioThreshold = 0.50,
                ProbeCooldownSeconds = 10,
            }),
            NullLogger<CanaryOutageGuard>.Instance);

        // 5 failing endpoints out of 10 (50%, not > 50%) -> does not probe yet
        for (var i = 0; i < 5; i++)
        {
            var suppressed = await guard.EvaluateAsync(NetworkFail(Guid.CreateVersion7(), start), 10, CancellationToken.None);
            suppressed.Should().BeFalse();
        }

        await probe.DidNotReceive().IsNetworkReachableAsync(Arg.Any<CancellationToken>());

        // 6th failing endpoint (60% > 50%) -> probes canary, fails -> activates outage guard
        var outage = await guard.EvaluateAsync(NetworkFail(Guid.CreateVersion7(), start), 10, CancellationToken.None);
        outage.Should().BeTrue();
        guard.IsLocalNetworkOutage.Should().BeTrue();

        // Advance past cooldown and restore canary connectivity -> clears outage
        probe.IsNetworkReachableAsync(Arg.Any<CancellationToken>()).Returns(true);
        fakeTime.Advance(TimeSpan.FromSeconds(11));

        var cleared = await guard.EvaluateAsync(NetworkFail(Guid.CreateVersion7(), fakeTime.GetUtcNow()), 10, CancellationToken.None);
        cleared.Should().BeFalse();
        guard.IsLocalNetworkOutage.Should().BeFalse();
    }

    [Fact]
    public async Task EvaluateAsync_Disabled_NeverSuppresses()
    {
        var probe = Substitute.For<ICanaryProbe>();
        var fakeTime = new FakeTimeProvider();
        var guard = new CanaryOutageGuard(
            probe,
            fakeTime,
            Options.Create(new CanaryOptions { Enabled = false }),
            NullLogger<CanaryOutageGuard>.Instance);

        var result = await guard.EvaluateAsync(NetworkFail(Guid.CreateVersion7(), fakeTime.GetUtcNow()), 20, CancellationToken.None);

        result.Should().BeFalse();
        await probe.DidNotReceive().IsNetworkReachableAsync(Arg.Any<CancellationToken>());
    }

    private static CheckOutcome NetworkFail(Guid id, DateTimeOffset at)
        => new(id, at, at, IsSuccess: false, StatusCode: null, LatencyMs: 3000, ErrorType.Timeout, "Timeout");
}
