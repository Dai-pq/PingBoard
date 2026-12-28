using System.Diagnostics.Metrics;

namespace PingBoard.Infrastructure.Monitoring;

/// <summary>
/// Central monitoring metrics (OpenTelemetry/Meter compatible plus fast lock-free counters).
/// </summary>
public sealed class MonitoringMetrics : IDisposable
{
    public const string MeterName = "PingBoard.Monitoring";

    private readonly Meter _meter = new(MeterName, "1.0.0");
    private readonly Counter<long> _skippedInFlightCounter;
    private readonly Counter<long> _checksCounter;
    private readonly Histogram<double> _schedulerLagHistogram;

    private long _skippedInFlightTotal;
    private long _checksSuccessTotal;
    private long _checksFailureTotal;
    private int _activeWorkers;

    public MonitoringMetrics()
    {
        _skippedInFlightCounter = _meter.CreateCounter<long>(
            "pingboard_skipped_inflight_total",
            description: "Total scheduled checks skipped because a previous check for the same endpoint was still in flight.");

        _checksCounter = _meter.CreateCounter<long>(
            "pingboard_checks_total",
            description: "Total completed monitor checks.");

        _schedulerLagHistogram = _meter.CreateHistogram<double>(
            "pingboard_scheduler_lag_ms",
            unit: "ms",
            description: "Delay in milliseconds between scheduled check time and worker execution start.");

        _meter.CreateObservableGauge(
            "pingboard_active_workers",
            () => Volatile.Read(ref _activeWorkers),
            description: "Number of monitor worker tasks currently executing a check.");
    }

    public long SkippedInFlightTotal => Interlocked.Read(ref _skippedInFlightTotal);

    public long ChecksSuccessTotal => Interlocked.Read(ref _checksSuccessTotal);

    public long ChecksFailureTotal => Interlocked.Read(ref _checksFailureTotal);

    public int ActiveWorkers => Volatile.Read(ref _activeWorkers);

    public void RecordSkippedInFlight()
    {
        Interlocked.Increment(ref _skippedInFlightTotal);
        _skippedInFlightCounter.Add(1);
    }

    public void RecordSchedulerLag(double lagMs)
    {
        _schedulerLagHistogram.Record(Math.Max(0, lagMs));
    }

    public void RecordCheckOutcome(bool isSuccess)
    {
        if (isSuccess)
        {
            Interlocked.Increment(ref _checksSuccessTotal);
            _checksCounter.Add(1, new KeyValuePair<string, object?>("result", "success"));
        }
        else
        {
            Interlocked.Increment(ref _checksFailureTotal);
            _checksCounter.Add(1, new KeyValuePair<string, object?>("result", "failure"));
        }
    }

    public void IncrementActiveWorkers() => Interlocked.Increment(ref _activeWorkers);

    public void DecrementActiveWorkers() => Interlocked.Decrement(ref _activeWorkers);

    public void Dispose() => _meter.Dispose();
}
