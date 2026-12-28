using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;
using PingBoard.Domain.Entities;

namespace PingBoard.Infrastructure.Monitoring;

/// <summary>
/// Deterministic in-memory scheduling engine backed by a <see cref="PriorityQueue{TElement,TPriority}"/>
/// with initial Jitter, Fast-Retry support, and instant wake-up signaling.
/// </summary>
public sealed class MonitorSchedulerEngine : IMonitorScheduleNotifier, IDisposable
{
    private readonly TimeProvider _timeProvider;
    private readonly Func<double> _randomNextDouble;
    private readonly Lock _gate = new();
    private readonly PriorityQueue<QueueItem, DateTimeOffset> _queue = new();
    private readonly Dictionary<Guid, TrackedEndpoint> _tracked = [];
    private readonly ConcurrentDictionary<Guid, MonitorEndpoint> _endpointSnapshot = new();
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);

    private int _reloadRequested = 1;

    public MonitorSchedulerEngine(TimeProvider timeProvider)
        : this(timeProvider, static () => Random.Shared.NextDouble())
    {
    }

    internal MonitorSchedulerEngine(TimeProvider timeProvider, Func<double> randomNextDouble)
    {
        _timeProvider = timeProvider;
        _randomNextDouble = randomNextDouble;
    }

    public bool TryGetEndpoint(Guid monitorEndpointId, out MonitorEndpoint? endpoint)
        => _endpointSnapshot.TryGetValue(monitorEndpointId, out endpoint);

    public bool ConsumeReloadRequest()
        => Interlocked.Exchange(ref _reloadRequested, 0) == 1;

    public void NotifyEndpointsChanged()
    {
        Interlocked.Exchange(ref _reloadRequested, 1);
        SignalWakeUp();
    }

    public void NotifyCheckCompleted(Guid monitorEndpointId, bool isSuccess)
    {
        if (RecordCheckOutcome(monitorEndpointId, isSuccess, _timeProvider.GetUtcNow()))
        {
            SignalWakeUp();
        }
    }

    public Task WaitForSignalAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (timeout <= TimeSpan.Zero)
        {
            return Task.CompletedTask;
        }

        return WaitCoreAsync(timeout, cancellationToken);
    }

    public void SyncEndpoints(IReadOnlyCollection<MonitorEndpoint> activeEndpoints, DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            var activeIds = new HashSet<Guid>(activeEndpoints.Count);

            foreach (var endpoint in activeEndpoints)
            {
                activeIds.Add(endpoint.Id);
                _endpointSnapshot[endpoint.Id] = endpoint;

                if (_tracked.TryGetValue(endpoint.Id, out var existing))
                {
                    UpdateExistingEndpoint(existing, endpoint, nowUtc);
                }
                else
                {
                    AddNewEndpoint(endpoint, nowUtc);
                }
            }

            RemoveInactiveEndpoints(activeIds);
        }
    }

    public DateTimeOffset? PeekNextDueUtc()
    {
        lock (_gate)
        {
            PruneStaleHead();
            return _queue.TryPeek(out _, out var dueAt) ? dueAt : null;
        }
    }

    public IReadOnlyList<CheckJob> DequeueDueJobs(DateTimeOffset nowUtc)
    {
        var jobs = new List<CheckJob>();
        lock (_gate)
        {
            while (_queue.TryPeek(out var item, out var dueAt) && dueAt <= nowUtc)
            {
                _queue.Dequeue();

                if (!_tracked.TryGetValue(item.EndpointId, out var tracked)
                    || tracked.Generation != item.Generation)
                {
                    continue;
                }

                jobs.Add(new CheckJob(item.EndpointId, dueAt));

                var nextInterval = ComputeNextInterval(tracked);
                var nextDue = nowUtc + nextInterval;
                tracked.Generation++;
                tracked.NextDueUtc = nextDue;
                _queue.Enqueue(new QueueItem(item.EndpointId, tracked.Generation), nextDue);
            }
        }

        return jobs;
    }

    public bool RecordCheckOutcome(Guid monitorEndpointId, bool isSuccess, DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            if (!_tracked.TryGetValue(monitorEndpointId, out var tracked))
            {
                return false;
            }

            if (isSuccess)
            {
                tracked.ConsecutiveFailures = 0;
                return false;
            }

            tracked.ConsecutiveFailures++;
            if (!IsFastRetryActive(tracked))
            {
                return false;
            }

            var fastDue = nowUtc + ComputeNextInterval(tracked);
            if (fastDue < tracked.NextDueUtc)
            {
                tracked.Generation++;
                tracked.NextDueUtc = fastDue;
                _queue.Enqueue(new QueueItem(monitorEndpointId, tracked.Generation), fastDue);
                return true;
            }

            return false;
        }
    }

    public void Dispose() => _wakeSignal.Dispose();

    private void AddNewEndpoint(MonitorEndpoint endpoint, DateTimeOffset nowUtc)
    {
        var jitterFraction = Math.Clamp(_randomNextDouble(), 0.0, 1.0);
        var jitter = TimeSpan.FromSeconds(jitterFraction * Math.Max(1, endpoint.IntervalSeconds));
        var dueAt = nowUtc + jitter;

        var tracked = new TrackedEndpoint(endpoint)
        {
            ConsecutiveFailures = endpoint.Runtime?.ConsecutiveFailures ?? 0,
            Generation = 1,
            NextDueUtc = dueAt,
        };

        _tracked[endpoint.Id] = tracked;
        _queue.Enqueue(new QueueItem(endpoint.Id, tracked.Generation), dueAt);
    }

    private void UpdateExistingEndpoint(TrackedEndpoint existing, MonitorEndpoint updated, DateTimeOffset nowUtc)
    {
        var configChanged = existing.Endpoint.Version != updated.Version
            || existing.Endpoint.IntervalSeconds != updated.IntervalSeconds
            || existing.Endpoint.RetryIntervalSeconds != updated.RetryIntervalSeconds
            || existing.Endpoint.FailureThreshold != updated.FailureThreshold;

        existing.Endpoint = updated;
        if (!configChanged)
        {
            return;
        }

        if (updated.Runtime is not null && updated.Runtime.ConsecutiveFailures == 0)
        {
            existing.ConsecutiveFailures = 0;
        }

        var maxAllowedDue = nowUtc + ComputeNextInterval(existing);
        if (existing.NextDueUtc > maxAllowedDue)
        {
            existing.Generation++;
            existing.NextDueUtc = maxAllowedDue;
            _queue.Enqueue(new QueueItem(updated.Id, existing.Generation), maxAllowedDue);
        }
    }

    private void RemoveInactiveEndpoints(HashSet<Guid> activeIds)
    {
        List<Guid>? toRemove = null;
        foreach (var id in _tracked.Keys)
        {
            if (!activeIds.Contains(id))
            {
                toRemove ??= [];
                toRemove.Add(id);
            }
        }

        if (toRemove is null)
        {
            return;
        }

        foreach (var id in toRemove)
        {
            _tracked.Remove(id);
            _endpointSnapshot.TryRemove(id, out _);
        }
    }

    private void PruneStaleHead()
    {
        while (_queue.TryPeek(out var item, out _))
        {
            if (_tracked.TryGetValue(item.EndpointId, out var tracked)
                && tracked.Generation == item.Generation)
            {
                break;
            }

            _queue.Dequeue();
        }
    }

    private static bool IsFastRetryActive(TrackedEndpoint tracked)
        => tracked.ConsecutiveFailures > 0
           && tracked.ConsecutiveFailures < tracked.Endpoint.FailureThreshold;

    private static TimeSpan ComputeNextInterval(TrackedEndpoint tracked)
    {
        var baseInterval = Math.Max(1, tracked.Endpoint.IntervalSeconds);
        if (IsFastRetryActive(tracked))
        {
            var retry = Math.Max(1, tracked.Endpoint.RetryIntervalSeconds);
            return TimeSpan.FromSeconds(Math.Min(retry, baseInterval));
        }

        return TimeSpan.FromSeconds(baseInterval);
    }

    private void SignalWakeUp()
    {
        if (_wakeSignal.CurrentCount == 0)
        {
            try
            {
                _wakeSignal.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already signaled
            }
        }
    }

    private async Task WaitCoreAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var delayCts = new CancellationTokenSource(timeout, _timeProvider);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, delayCts.Token);

        try
        {
            await _wakeSignal.WaitAsync(linkedCts.Token);
        }
        catch (OperationCanceledException) when (delayCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // Normal timer wake-up
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct QueueItem(Guid EndpointId, long Generation);

    private sealed class TrackedEndpoint(MonitorEndpoint endpoint)
    {
        public MonitorEndpoint Endpoint { get; set; } = endpoint;

        public int ConsecutiveFailures { get; set; }

        public long Generation { get; set; }

        public DateTimeOffset NextDueUtc { get; set; }
    }
}
