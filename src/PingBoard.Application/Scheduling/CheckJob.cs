namespace PingBoard.Application.Scheduling;

public sealed record CheckJob(Guid MonitorEndpointId, DateTimeOffset ScheduledAtUtc);
