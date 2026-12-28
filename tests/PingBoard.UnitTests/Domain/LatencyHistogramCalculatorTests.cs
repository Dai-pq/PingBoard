using AwesomeAssertions;
using PingBoard.Domain.Services;
using Xunit;

namespace PingBoard.UnitTests.Domain;

public sealed class LatencyHistogramCalculatorTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(24, 0)]
    [InlineData(25, 1)]
    [InlineData(49, 1)]
    [InlineData(50, 2)]
    [InlineData(299, 5)]
    [InlineData(300, 6)]
    [InlineData(4999, 12)]
    [InlineData(5000, 13)]
    [InlineData(9000, 13)]
    public void GetBucketIndex_MatchesPostgreSqlWidthBucketBoundaries(int latencyMs, int expectedBucket)
    {
        LatencyHistogramCalculator.GetBucketIndex(latencyMs).Should().Be(expectedBucket);
    }

    [Fact]
    public void ComputePercentile_MergesMultiHourBucketsWithoutAveragingP95()
    {
        // Hour 1: 100 fast checks (30ms -> bucket 1 [25,50))
        var hour1 = LatencyHistogramCalculator.BuildBuckets(Enumerable.Repeat(30, 100));
        // Hour 2: 10 checks at 1200ms (bucket 9 [1000,1500))
        var hour2 = LatencyHistogramCalculator.BuildBuckets(Enumerable.Repeat(1200, 10));

        // Combined: 110 checks total, 95th percentile rank = 104.5 -> sits inside bucket 9 ([1000, 1500))
        var merged = LatencyHistogramCalculator.MergeBuckets([hour1, hour2]);
        var p95 = LatencyHistogramCalculator.ComputePercentile(merged, 0.95);

        p95.Should().BeInRange(1000.0, 1500.0);
    }

    [Fact]
    public void ComputePercentile_EmptyBuckets_ReturnsZero()
    {
        LatencyHistogramCalculator.ComputePercentile(new int[14]).Should().Be(0);
    }
}
