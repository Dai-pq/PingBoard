using PingBoard.Application.Interfaces;

namespace PingBoard.Infrastructure.Monitoring;

public sealed class SchedulerHeartbeat(TimeProvider timeProvider) : ISchedulerHeartbeat
{
    private long _lastTickTicks = timeProvider.GetUtcNow().UtcTicks;

    public DateTimeOffset LastTickUtc => new(Interlocked.Read(ref _lastTickTicks), TimeSpan.Zero);

    public void RecordTick(DateTimeOffset utcNow)
    {
        Interlocked.Exchange(ref _lastTickTicks, utcNow.UtcTicks);
    }
}
