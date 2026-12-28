using System.Diagnostics.CodeAnalysis;

namespace PingBoard.Domain.Entities;

public sealed class HourlyStat
{
    public const int BucketCount = 14;

    public long Id { get; set; }

    public Guid MonitorEndpointId { get; set; }

    public DateTimeOffset HourUtc { get; set; }

    public int TotalCount { get; set; }

    public int FailedCount { get; set; }

    public int DegradedCount { get; set; }

    /// <summary>
    /// Sum of latencies in milliseconds across successful checks only (<c>is_success = true</c>).
    /// </summary>
    public long SumLatencyMs { get; set; }

    /// <summary>
    /// Average latency in milliseconds across successful checks only.
    /// </summary>
    public double AvgLatencyMs { get; set; }

    /// <summary>
    /// 95th percentile latency in milliseconds across successful checks only.
    /// </summary>
    public double P95LatencyMs { get; set; }

    /// <summary>
    /// Fixed 14-bucket histogram computed via PostgreSQL <c>width_bucket</c> over successful checks.
    /// </summary>
    [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "Mapped directly to PostgreSQL integer[] column by Npgsql.")]
    public int[] LatencyBuckets { get; set; } = new int[BucketCount];

    public MonitorEndpoint? MonitorEndpoint { get; set; }
}
