using PingBoard.Domain.Enums;

namespace PingBoard.Domain.Entities;

public sealed class AlertChannel
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public AlertChannelType Type { get; set; }

    public string EncryptedConfig { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public ICollection<MonitorEndpointChannel> MonitorEndpoints { get; } = [];
}
