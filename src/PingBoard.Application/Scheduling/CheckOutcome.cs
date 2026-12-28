using PingBoard.Domain.Enums;

namespace PingBoard.Application.Scheduling;

public sealed record CheckOutcome(
    Guid MonitorEndpointId,
    DateTimeOffset ScheduledAtUtc,
    DateTimeOffset CheckedAtUtc,
    bool IsSuccess,
    int? StatusCode,
    int LatencyMs,
    ErrorType ErrorType,
    string? ErrorMessage);
