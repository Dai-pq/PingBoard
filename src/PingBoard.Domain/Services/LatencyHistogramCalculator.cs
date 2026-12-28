namespace PingBoard.Domain.Services;

/// <summary>
/// Fixed 14-bucket latency histogram matching PostgreSQL
/// <c>width_bucket(latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000])</c>.
/// Only successful checks (<c>is_success = true</c>) should be recorded into buckets.
/// </summary>
public static class LatencyHistogramCalculator
{
    public const int BucketCount = 14;
    private const double OverflowUpperBoundMs = 10_000.0;

    private static readonly int[] Thresholds = [25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000];

    public static int GetBucketIndex(int latencyMs)
    {
        for (var i = 0; i < Thresholds.Length; i++)
        {
            if (latencyMs < Thresholds[i])
            {
                return i;
            }
        }

        return Thresholds.Length;
    }

    public static int[] BuildBuckets(IEnumerable<int> successfulLatenciesMs)
    {
        var buckets = new int[BucketCount];
        foreach (var latency in successfulLatenciesMs)
        {
            buckets[GetBucketIndex(latency)]++;
        }

        return buckets;
    }

    public static int[] MergeBuckets(IEnumerable<int[]> bucketArrays)
    {
        var merged = new int[BucketCount];
        foreach (var arr in bucketArrays)
        {
            if (arr is null)
            {
                continue;
            }

            var len = Math.Min(arr.Length, BucketCount);
            for (var i = 0; i < len; i++)
            {
                merged[i] += arr[i];
            }
        }

        return merged;
    }

    public static double ComputePercentile(ReadOnlySpan<int> buckets, double percentile = 0.95)
    {
        if (buckets.Length == 0)
        {
            return 0;
        }

        long total = 0;
        var len = Math.Min(buckets.Length, BucketCount);
        for (var i = 0; i < len; i++)
        {
            if (buckets[i] > 0)
            {
                total += buckets[i];
            }
        }

        if (total == 0)
        {
            return 0;
        }

        var clampedPercentile = Math.Clamp(percentile, 0.0, 1.0);
        var targetRank = total * clampedPercentile;
        long cumulative = 0;

        for (var i = 0; i < len; i++)
        {
            var count = Math.Max(0, buckets[i]);
            var prev = cumulative;
            cumulative += count;

            if (cumulative >= targetRank && count > 0)
            {
                var lower = i == 0 ? 0.0 : Thresholds[i - 1];
                var upper = i < Thresholds.Length ? Thresholds[i] : OverflowUpperBoundMs;
                var fraction = (targetRank - prev) / count;
                return Math.Round(lower + (fraction * (upper - lower)), 2, MidpointRounding.AwayFromZero);
            }
        }

        return Thresholds[^1];
    }
}
