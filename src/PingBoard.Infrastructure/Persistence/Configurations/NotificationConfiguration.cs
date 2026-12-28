using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PingBoard.Domain.Entities;

namespace PingBoard.Infrastructure.Persistence.Configurations;

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("notifications");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .UseIdentityAlwaysColumn();

        builder.Property(x => x.Type)
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(x => x.Status)
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(x => x.PayloadJson)
            .HasColumnType("jsonb")
            .IsRequired();

        builder.Property(x => x.LastError)
            .HasMaxLength(1000);

        builder.HasIndex(x => new { x.Status, x.NextRetryAt });

        builder.HasIndex(x => new { x.AlertChannelId, x.MonitorEndpointId, x.CreatedAt });

        builder.HasOne(x => x.MonitorEndpoint)
            .WithMany()
            .HasForeignKey(x => x.MonitorEndpointId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Incident)
            .WithMany()
            .HasForeignKey(x => x.IncidentId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(x => x.AlertChannel)
            .WithMany()
            .HasForeignKey(x => x.AlertChannelId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
