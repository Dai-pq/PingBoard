using PingBoard.Domain.Enums;

namespace PingBoard.Domain.Entities;

public sealed class Incident
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid MonitorEndpointId { get; set; }

    public IncidentType Type { get; set; } = IncidentType.Down;

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }

    public ErrorType ErrorType { get; set; } = ErrorType.None;

    public string? Cause { get; set; }

    public MonitorEndpoint? MonitorEndpoint { get; set; }
}
