namespace PingBoard.Application.Scheduling;

public sealed class SchedulerOptions
{
    public const string SectionName = "PingBoard:Scheduler";

    public int WorkerCount { get; set; } = 100;

    public int JobChannelCapacity { get; set; } = 1000;

    public int ResultChannelCapacity { get; set; } = 2000;

    public int BatchWriteSize { get; set; } = 100;

    public int BatchWriteIntervalSeconds { get; set; } = 2;

    public int HeartbeatIntervalSeconds { get; set; } = 10;

    public int HeartbeatStaleThresholdSeconds { get; set; } = 30;

    public int WatchdogRestartThresholdSeconds { get; set; } = 60;
}
