using System.Globalization;
using PingBoard.Application.Scheduling;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;

namespace PingBoard.Infrastructure.Monitoring;

public sealed record IncidentAlertPayload(
    Guid MonitorEndpointId,
    string MonitorName,
    string MonitorUrl,
    NotificationType NotificationType,
    Guid? IncidentId,
    ErrorType ErrorType,
    int? StatusCode,
    int LatencyMs,
    string? Cause,
    DateTimeOffset OccurredAtUtc,
    long? DurationSeconds);

public sealed record IncidentEvaluationResult(
    Incident? ClosedIncident,
    Incident? OpenedIncident,
    IncidentAlertPayload? Alert);

/// <summary>
/// Single-threaded deterministic state machine handling Up / Degraded / Down incident transitions.
/// </summary>
public static class IncidentEvaluator
{
    private const int MaxCauseLength = 500;

    public static IncidentEvaluationResult Evaluate(
        MonitorEndpoint endpoint,
        MonitorRuntime runtime,
        Incident? openIncident,
        CheckOutcome outcome,
        bool suppressNewIncidents)
    {
        runtime.LastCheckedAt = outcome.CheckedAtUtc;
        runtime.LastLatencyMs = outcome.LatencyMs;
        runtime.LastStatusCode = outcome.StatusCode;
        runtime.LastErrorType = outcome.ErrorType;
        runtime.UpdatedAt = outcome.CheckedAtUtc;

        return outcome.IsSuccess
            ? EvaluateSuccess(endpoint, runtime, openIncident, outcome, suppressNewIncidents)
            : EvaluateFailure(endpoint, runtime, openIncident, outcome, suppressNewIncidents);
    }

    private static IncidentEvaluationResult EvaluateFailure(
        MonitorEndpoint endpoint,
        MonitorRuntime runtime,
        Incident? openIncident,
        CheckOutcome outcome,
        bool suppressNewIncidents)
    {
        runtime.ConsecutiveFailures++;
        runtime.ConsecutiveSuccesses = 0;
        runtime.ConsecutiveSlowChecks = 0;

        if (runtime.ConsecutiveFailures < Math.Max(1, endpoint.FailureThreshold))
        {
            return new IncidentEvaluationResult(ClosedIncident: null, OpenedIncident: null, Alert: null);
        }

        if (openIncident is { Type: IncidentType.Down })
        {
            runtime.State = MonitorState.Down;
            return new IncidentEvaluationResult(ClosedIncident: null, OpenedIncident: null, Alert: null);
        }

        if (suppressNewIncidents)
        {
            return new IncidentEvaluationResult(ClosedIncident: null, OpenedIncident: null, Alert: null);
        }

        Incident? closedDegraded = null;
        if (openIncident is { Type: IncidentType.Degraded })
        {
            openIncident.ResolvedAt = outcome.CheckedAtUtc;
            openIncident.Cause = Truncate(openIncident.Cause ?? "Escalated to Down");
            closedDegraded = openIncident;
        }

        var cause = Truncate(outcome.ErrorMessage ?? outcome.ErrorType.ToString());
        var newDownIncident = new Incident
        {
            Id = Guid.CreateVersion7(),
            MonitorEndpointId = endpoint.Id,
            Type = IncidentType.Down,
            StartedAt = outcome.CheckedAtUtc,
            ErrorType = outcome.ErrorType,
            Cause = cause,
        };

        runtime.State = MonitorState.Down;

        var alert = new IncidentAlertPayload(
            endpoint.Id,
            endpoint.Name,
            endpoint.Url,
            NotificationType.Down,
            newDownIncident.Id,
            outcome.ErrorType,
            outcome.StatusCode,
            outcome.LatencyMs,
            cause,
            outcome.CheckedAtUtc,
            DurationSeconds: null);

        return new IncidentEvaluationResult(closedDegraded, newDownIncident, alert);
    }

    private static IncidentEvaluationResult EvaluateSuccess(
        MonitorEndpoint endpoint,
        MonitorRuntime runtime,
        Incident? openIncident,
        CheckOutcome outcome,
        bool suppressNewIncidents)
    {
        runtime.ConsecutiveFailures = 0;
        runtime.ConsecutiveSuccesses++;

        var isSlow = endpoint.LatencyThresholdMs.HasValue
            && outcome.LatencyMs > endpoint.LatencyThresholdMs.Value;

        runtime.ConsecutiveSlowChecks = isSlow ? runtime.ConsecutiveSlowChecks + 1 : 0;

        if (openIncident is { Type: IncidentType.Down })
        {
            return TryResolveIncident(endpoint, runtime, openIncident, outcome, NotificationType.Up);
        }

        if (openIncident is { Type: IncidentType.Degraded })
        {
            return isSlow
                ? new IncidentEvaluationResult(ClosedIncident: null, OpenedIncident: null, Alert: null)
                : TryResolveIncident(endpoint, runtime, openIncident, outcome, NotificationType.Recovered);
        }

        if (isSlow
            && runtime.ConsecutiveSlowChecks >= Math.Max(1, endpoint.DegradedThreshold)
            && !suppressNewIncidents)
        {
            return OpenDegradedIncident(endpoint, runtime, outcome);
        }

        if (runtime.State is MonitorState.Unknown or MonitorState.Paused)
        {
            runtime.State = MonitorState.Up;
        }

        return new IncidentEvaluationResult(ClosedIncident: null, OpenedIncident: null, Alert: null);
    }

    private static IncidentEvaluationResult TryResolveIncident(
        MonitorEndpoint endpoint,
        MonitorRuntime runtime,
        Incident openIncident,
        CheckOutcome outcome,
        NotificationType recoveryType)
    {
        if (runtime.ConsecutiveSuccesses < Math.Max(1, endpoint.SuccessThreshold))
        {
            return new IncidentEvaluationResult(ClosedIncident: null, OpenedIncident: null, Alert: null);
        }

        openIncident.ResolvedAt = outcome.CheckedAtUtc;
        runtime.State = MonitorState.Up;

        var durationSeconds = Math.Max(0, (long)(outcome.CheckedAtUtc - openIncident.StartedAt).TotalSeconds);
        var alert = new IncidentAlertPayload(
            endpoint.Id,
            endpoint.Name,
            endpoint.Url,
            recoveryType,
            openIncident.Id,
            ErrorType.None,
            outcome.StatusCode,
            outcome.LatencyMs,
            openIncident.Cause,
            outcome.CheckedAtUtc,
            durationSeconds);

        return new IncidentEvaluationResult(openIncident, OpenedIncident: null, alert);
    }

    private static IncidentEvaluationResult OpenDegradedIncident(
        MonitorEndpoint endpoint,
        MonitorRuntime runtime,
        CheckOutcome outcome)
    {
        var cause = Truncate(string.Create(
            CultureInfo.InvariantCulture,
            $"Latency {outcome.LatencyMs} ms exceeded threshold {endpoint.LatencyThresholdMs} ms."));

        var degradedIncident = new Incident
        {
            Id = Guid.CreateVersion7(),
            MonitorEndpointId = endpoint.Id,
            Type = IncidentType.Degraded,
            StartedAt = outcome.CheckedAtUtc,
            ErrorType = ErrorType.None,
            Cause = cause,
        };

        runtime.State = MonitorState.Degraded;

        var alert = new IncidentAlertPayload(
            endpoint.Id,
            endpoint.Name,
            endpoint.Url,
            NotificationType.Degraded,
            degradedIncident.Id,
            ErrorType.None,
            outcome.StatusCode,
            outcome.LatencyMs,
            cause,
            outcome.CheckedAtUtc,
            DurationSeconds: null);

        return new IncidentEvaluationResult(ClosedIncident: null, degradedIncident, alert);
    }

    private static string Truncate(string value)
        => value.Length <= MaxCauseLength ? value : value[..MaxCauseLength];
}
