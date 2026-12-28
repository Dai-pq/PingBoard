using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PingBoard.Domain.Entities;

namespace PingBoard.Infrastructure.Persistence.Configurations;

public sealed class HourlyStatConfiguration : IEntityTypeConfiguration<HourlyStat>
{
    public void Configure(EntityTypeBuilder<HourlyStat> builder)
    {
        builder.ToTable("hourly_stats");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .UseIdentityAlwaysColumn();

        builder.Property(x => x.P95LatencyMs)
            .HasColumnName("p95_latency_ms");

        builder.Property(x => x.LatencyBuckets)
            .HasColumnType("integer[]")
            .IsRequired();

        builder.HasIndex(x => new { x.MonitorEndpointId, x.HourUtc })
            .IsUnique();

        builder.HasOne(x => x.MonitorEndpoint)
            .WithMany()
            .HasForeignKey(x => x.MonitorEndpointId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
