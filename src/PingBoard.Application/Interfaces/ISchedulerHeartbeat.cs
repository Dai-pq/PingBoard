namespace PingBoard.Application.Interfaces;

public interface ISchedulerHeartbeat
{
    DateTimeOffset LastTickUtc { get; }

    void RecordTick(DateTimeOffset utcNow);
}
