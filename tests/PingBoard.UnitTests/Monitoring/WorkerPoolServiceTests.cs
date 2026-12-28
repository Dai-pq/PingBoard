using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Monitoring;
using Xunit;

namespace PingBoard.UnitTests.Monitoring;

public sealed class WorkerPoolServiceTests
{
    [Fact]
    public async Task ProcessJobAsync_SkipsOverlappingCheckForSameEndpointAndRecordsMetric()
    {
        var start = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var fakeTime = new FakeTimeProvider(start);
        var options = Options.Create(new SchedulerOptions { WorkerCount = 4 });
        var channels = new MonitoringChannels(options);
        using var metrics = new MonitoringMetrics();
        using var engine = new MonitorSchedulerEngine(fakeTime, () => 0.0);

        var endpoint = new MonitorEndpoint
        {
            Id = Guid.CreateVersion7(),
            Name = "Slow API",
            Url = "https://example.com/slow",
            Type = MonitorType.Http,
            IntervalSeconds = 60,
            RetryIntervalSeconds = 15,
            TimeoutSeconds = 10,
        };
        engine.SyncEndpoints([endpoint], start);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checker = Substitute.For<IMonitorChecker>();
        checker.SupportedType.Returns(MonitorType.Http);
        checker.CheckAsync(endpoint, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(async callInfo =>
            {
                await gate.Task;
                return new CheckOutcome(
                    endpoint.Id,
                    callInfo.ArgAt<DateTimeOffset>(1),
                    fakeTime.GetUtcNow(),
                    IsSuccess: true,
                    StatusCode: 200,
                    LatencyMs: 50,
                    ErrorType: ErrorType.None,
                    ErrorMessage: null);
            });

        using var workerPool = new WorkerPoolService(
            channels,
            engine,
            [checker],
            metrics,
            fakeTime,
            options,
            NullLogger<WorkerPoolService>.Instance);

        var firstJobTask = workerPool.ProcessJobAsync(new CheckJob(endpoint.Id, start), CancellationToken.None);

        // Second overlapping job for same endpoint must be skipped by In-Flight Guard
        await workerPool.ProcessJobAsync(new CheckJob(endpoint.Id, start.AddSeconds(1)), CancellationToken.None);

        metrics.SkippedInFlightTotal.Should().Be(1);

        gate.SetResult();
        await firstJobTask;

        metrics.ChecksSuccessTotal.Should().Be(1);
        channels.Results.Reader.TryRead(out var outcome).Should().BeTrue();
        outcome!.IsSuccess.Should().BeTrue();
        outcome.StatusCode.Should().Be(200);
    }
}
