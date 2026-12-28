using AwesomeAssertions;
using PingBoard.Application.Scheduling;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Monitoring;
using Xunit;

namespace PingBoard.UnitTests.Monitoring;

public sealed class IncidentEvaluatorTests
{
    [Fact]
    public void Evaluate_OpensDownAfterFailureThresholdAndResolvesAfterSuccessThreshold()
    {
        var t0 = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var endpoint = CreateEndpoint(failureThreshold: 3, successThreshold: 2);
        var runtime = new MonitorRuntime { MonitorEndpointId = endpoint.Id, State = MonitorState.Up };

        // Failures 1 & 2 do not open incident yet
        IncidentEvaluator.Evaluate(endpoint, runtime, null, Fail(endpoint.Id, t0), false).OpenedIncident.Should().BeNull();
        IncidentEvaluator.Evaluate(endpoint, runtime, null, Fail(endpoint.Id, t0.AddSeconds(15)), false).OpenedIncident.Should().BeNull();
        runtime.ConsecutiveFailures.Should().Be(2);
        runtime.State.Should().Be(MonitorState.Up);

        // Failure 3 opens Down incident
        var downEval = IncidentEvaluator.Evaluate(endpoint, runtime, null, Fail(endpoint.Id, t0.AddSeconds(30)), false);
        downEval.OpenedIncident.Should().NotBeNull();
        downEval.OpenedIncident!.Type.Should().Be(IncidentType.Down);
        downEval.Alert.Should().NotBeNull();
        downEval.Alert!.NotificationType.Should().Be(NotificationType.Down);
        runtime.State.Should().Be(MonitorState.Down);

        var openIncident = downEval.OpenedIncident;

        // Failure 4 while already Down does not open duplicate incident
        IncidentEvaluator.Evaluate(endpoint, runtime, openIncident, Fail(endpoint.Id, t0.AddSeconds(90)), false)
            .OpenedIncident.Should().BeNull();

        // Success 1 does not resolve yet
        var ok1 = IncidentEvaluator.Evaluate(endpoint, runtime, openIncident, Ok(endpoint.Id, t0.AddSeconds(150), 80), false);
        ok1.ClosedIncident.Should().BeNull();
        runtime.State.Should().Be(MonitorState.Down);

        // Success 2 resolves Down incident and emits Up alert with duration
        var ok2 = IncidentEvaluator.Evaluate(endpoint, runtime, openIncident, Ok(endpoint.Id, t0.AddSeconds(210), 75), false);
        ok2.ClosedIncident.Should().Be(openIncident);
        openIncident.ResolvedAt.Should().Be(t0.AddSeconds(210));
        ok2.Alert.Should().NotBeNull();
        ok2.Alert!.NotificationType.Should().Be(NotificationType.Up);
        ok2.Alert.DurationSeconds.Should().Be(180);
        runtime.State.Should().Be(MonitorState.Up);
    }

    [Fact]
    public void Evaluate_OpensDegradedOnConsecutiveSlowChecks_AndEscalatesToDownCleanly()
    {
        var t0 = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var endpoint = CreateEndpoint(failureThreshold: 1, successThreshold: 2, degradedThreshold: 2, latencyThresholdMs: 500);
        var runtime = new MonitorRuntime { MonitorEndpointId = endpoint.Id, State = MonitorState.Up };

        // Slow #1 -> still Up
        IncidentEvaluator.Evaluate(endpoint, runtime, null, Ok(endpoint.Id, t0, 700), false).OpenedIncident.Should().BeNull();

        // Slow #2 -> opens Degraded
        var degradedEval = IncidentEvaluator.Evaluate(endpoint, runtime, null, Ok(endpoint.Id, t0.AddSeconds(60), 800), false);
        degradedEval.OpenedIncident.Should().NotBeNull();
        degradedEval.OpenedIncident!.Type.Should().Be(IncidentType.Degraded);
        degradedEval.Alert!.NotificationType.Should().Be(NotificationType.Degraded);
        runtime.State.Should().Be(MonitorState.Degraded);

        var degradedIncident = degradedEval.OpenedIncident;

        // Escalate to Down -> closes Degraded and opens Down
        var downEval = IncidentEvaluator.Evaluate(endpoint, runtime, degradedIncident, Fail(endpoint.Id, t0.AddSeconds(120)), false);
        downEval.ClosedIncident.Should().Be(degradedIncident);
        degradedIncident.ResolvedAt.Should().Be(t0.AddSeconds(120));
        downEval.OpenedIncident.Should().NotBeNull();
        downEval.OpenedIncident!.Type.Should().Be(IncidentType.Down);
        downEval.Alert!.NotificationType.Should().Be(NotificationType.Down);
        runtime.State.Should().Be(MonitorState.Down);
    }

    [Fact]
    public void Evaluate_SuppressesNewIncidents_WhenCanaryOutageActive()
    {
        var t0 = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var endpoint = CreateEndpoint(failureThreshold: 1, successThreshold: 1);
        var runtime = new MonitorRuntime { MonitorEndpointId = endpoint.Id, State = MonitorState.Up };

        var eval = IncidentEvaluator.Evaluate(endpoint, runtime, null, Fail(endpoint.Id, t0), suppressNewIncidents: true);

        eval.OpenedIncident.Should().BeNull();
        eval.Alert.Should().BeNull();
        runtime.State.Should().Be(MonitorState.Up);
        runtime.ConsecutiveFailures.Should().Be(1);
    }

    private static MonitorEndpoint CreateEndpoint(
        int failureThreshold = 3,
        int successThreshold = 2,
        int degradedThreshold = 3,
        int? latencyThresholdMs = null)
        => new()
        {
            Id = Guid.CreateVersion7(),
            Name = "Checkout API",
            Url = "https://api.example.com/checkout",
            FailureThreshold = failureThreshold,
            SuccessThreshold = successThreshold,
            DegradedThreshold = degradedThreshold,
            LatencyThresholdMs = latencyThresholdMs,
        };

    private static CheckOutcome Ok(Guid id, DateTimeOffset at, int latencyMs)
        => new(id, at, at, IsSuccess: true, StatusCode: 200, LatencyMs: latencyMs, ErrorType.None, null);

    private static CheckOutcome Fail(Guid id, DateTimeOffset at)
        => new(id, at, at, IsSuccess: false, StatusCode: null, LatencyMs: 5000, ErrorType.Timeout, "Request timed out.");
}
