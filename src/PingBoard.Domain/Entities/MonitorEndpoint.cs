using PingBoard.Domain.Enums;

namespace PingBoard.Domain.Entities;

public sealed class MonitorEndpoint
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public MonitorType Type { get; set; } = MonitorType.Http;

    public string Method { get; set; } = "GET";

    public string? EncryptedHeaders { get; set; }

    public string? RequestBody { get; set; }

    public bool FollowRedirects { get; set; } = true;

    public bool IgnoreTlsErrors { get; set; }

    public int IntervalSeconds { get; set; } = 60;

    public int RetryIntervalSeconds { get; set; } = 15;

    public int TimeoutSeconds { get; set; } = 10;

    public string ExpectedStatusCodes { get; set; } = "200-399";

    public int? LatencyThresholdMs { get; set; }

    public int FailureThreshold { get; set; } = 3;

    public int SuccessThreshold { get; set; } = 2;

    public int DegradedThreshold { get; set; } = 3;

    public bool IsPaused { get; set; }

    public bool IsPublic { get; set; }

    public bool IsDeleted { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// Optimistic concurrency token mapped to PostgreSQL <c>xmin</c> system column.
    /// </summary>
    public uint Version { get; set; }

    public MonitorRuntime? Runtime { get; set; }

    public ICollection<MonitorEndpointChannel> Channels { get; } = [];
}
