using PingBoard.Domain.Enums;

namespace PingBoard.Domain.Entities;

public sealed class MonitorRuntime
{
    public Guid MonitorEndpointId { get; set; }

    public MonitorState State { get; set; } = MonitorState.Unknown;

    public int ConsecutiveFailures { get; set; }

    public int ConsecutiveSuccesses { get; set; }

    public int ConsecutiveSlowChecks { get; set; }

    public DateTimeOffset? LastCheckedAt { get; set; }

    public int? LastLatencyMs { get; set; }

    public int? LastStatusCode { get; set; }

    public ErrorType LastErrorType { get; set; } = ErrorType.None;

    public DateTimeOffset? SslExpiresAt { get; set; }

    public bool? SslIsValid { get; set; }

    public int? LastSslAlertDays { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public MonitorEndpoint? MonitorEndpoint { get; set; }
}
