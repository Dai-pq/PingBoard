using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;
using PingBoard.Domain.Enums;

namespace PingBoard.Infrastructure.Monitoring;

/// <summary>
/// Single-threaded sliding-window guard that suppresses false-positive incidents
/// when the monitoring host itself loses internet connectivity.
/// </summary>
public sealed class CanaryOutageGuard(
    ICanaryProbe canaryProbe,
    TimeProvider timeProvider,
    IOptions<CanaryOptions> options,
    ILogger<CanaryOutageGuard> logger)
{
    private readonly Dictionary<Guid, EndpointSample> _window = [];
    private DateTimeOffset? _lastProbeUtc;

    public bool IsLocalNetworkOutage { get; private set; }

    public async ValueTask<bool> EvaluateAsync(
        CheckOutcome outcome,
        int activeEndpointCount,
        CancellationToken cancellationToken)
    {
        var opts = options.Value;
        if (!opts.Enabled)
        {
            IsLocalNetworkOutage = false;
            return false;
        }

        var now = timeProvider.GetUtcNow();
        var isNetworkError = !outcome.IsSuccess && IsNetworkErrorType(outcome.ErrorType);
        _window[outcome.MonitorEndpointId] = new EndpointSample(isNetworkError, now);
        PruneExpiredSamples(now - TimeSpan.FromSeconds(Math.Max(10, opts.WindowSeconds)));

        var shouldProbe = ShouldRunCanaryProbe(opts, activeEndpointCount, now);
        if (shouldProbe)
        {
            _lastProbeUtc = now;
            var reachable = await canaryProbe.IsNetworkReachableAsync(cancellationToken);
            UpdateOutageState(!reachable);
        }

        return IsLocalNetworkOutage;
    }

    private bool ShouldRunCanaryProbe(CanaryOptions opts, int activeEndpointCount, DateTimeOffset now)
    {
        var cooldown = TimeSpan.FromSeconds(Math.Max(1, opts.ProbeCooldownSeconds));
        if (_lastProbeUtc.HasValue && (now - _lastProbeUtc.Value) < cooldown)
        {
            return false;
        }

        if (IsLocalNetworkOutage)
        {
            return true;
        }

        if (activeEndpointCount < opts.MinActiveEndpoints)
        {
            return false;
        }

        var failingCount = 0;
        foreach (var sample in _window.Values)
        {
            if (sample.IsNetworkError)
            {
                failingCount++;
            }
        }

        var failureRatio = (double)failingCount / activeEndpointCount;
        return failureRatio > opts.FailureRatioThreshold;
    }

    private void UpdateOutageState(bool outageDetected)
    {
        if (outageDetected && !IsLocalNetworkOutage)
        {
            IsLocalNetworkOutage = true;
            logger.LogWarning("Canary Outage Guard ACTIVATED: local network outage detected; suppressing new incidents.");
        }
        else if (!outageDetected && IsLocalNetworkOutage)
        {
            IsLocalNetworkOutage = false;
            logger.LogInformation("Canary Outage Guard CLEARED: local network connectivity restored.");
        }
    }

    private void PruneExpiredSamples(DateTimeOffset cutoff)
    {
        List<Guid>? expired = null;
        foreach (var (id, sample) in _window)
        {
            if (sample.ObservedAtUtc < cutoff)
            {
                expired ??= [];
                expired.Add(id);
            }
        }

        if (expired is null)
        {
            return;
        }

        foreach (var id in expired)
        {
            _window.Remove(id);
        }
    }

    private static bool IsNetworkErrorType(ErrorType errorType)
        => errorType is ErrorType.Dns or ErrorType.Timeout or ErrorType.ConnectionRefused;

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct EndpointSample(bool IsNetworkError, DateTimeOffset ObservedAtUtc);
}
