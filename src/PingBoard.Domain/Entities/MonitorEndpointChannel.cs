namespace PingBoard.Domain.Entities;

public sealed class MonitorEndpointChannel
{
    public Guid MonitorEndpointId { get; set; }

    public Guid AlertChannelId { get; set; }

    public MonitorEndpoint? MonitorEndpoint { get; set; }

    public AlertChannel? AlertChannel { get; set; }
}
