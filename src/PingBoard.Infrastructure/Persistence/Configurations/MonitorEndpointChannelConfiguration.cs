using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PingBoard.Domain.Entities;

namespace PingBoard.Infrastructure.Persistence.Configurations;

public sealed class MonitorEndpointChannelConfiguration : IEntityTypeConfiguration<MonitorEndpointChannel>
{
    public void Configure(EntityTypeBuilder<MonitorEndpointChannel> builder)
    {
        builder.ToTable("monitor_endpoint_channels");
        builder.HasKey(x => new { x.MonitorEndpointId, x.AlertChannelId });

        builder.HasOne(x => x.MonitorEndpoint)
            .WithMany(x => x.Channels)
            .HasForeignKey(x => x.MonitorEndpointId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.AlertChannel)
            .WithMany(x => x.MonitorEndpoints)
            .HasForeignKey(x => x.AlertChannelId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
