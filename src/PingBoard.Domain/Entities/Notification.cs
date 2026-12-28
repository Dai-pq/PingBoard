using PingBoard.Domain.Enums;

namespace PingBoard.Domain.Entities;

public sealed class Notification
{
    public long Id { get; set; }

    public Guid? MonitorEndpointId { get; set; }

    public Guid? IncidentId { get; set; }

    public Guid AlertChannelId { get; set; }

    public NotificationType Type { get; set; }

    public NotificationStatus Status { get; set; } = NotificationStatus.Pending;

    public int Attempts { get; set; }

    public DateTimeOffset NextRetryAt { get; set; }

    public string PayloadJson { get; set; } = "{}";

    public string? LastError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    public MonitorEndpoint? MonitorEndpoint { get; set; }

    public Incident? Incident { get; set; }

    public AlertChannel? AlertChannel { get; set; }
}
