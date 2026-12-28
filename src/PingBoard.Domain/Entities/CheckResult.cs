using PingBoard.Domain.Enums;

namespace PingBoard.Domain.Entities;

public sealed class CheckResult
{
    public long Id { get; set; }

    public Guid MonitorEndpointId { get; set; }

    public DateTimeOffset CheckedAt { get; set; }

    public bool IsSuccess { get; set; }

    public int? StatusCode { get; set; }

    public int LatencyMs { get; set; }

    public ErrorType ErrorType { get; set; } = ErrorType.None;

    public string? ErrorMessage { get; set; }

    public MonitorEndpoint? MonitorEndpoint { get; set; }
}
