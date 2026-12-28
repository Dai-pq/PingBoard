using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PingBoard.Domain.Entities;

namespace PingBoard.Infrastructure.Persistence.Configurations;

public sealed class MonitorEndpointConfiguration : IEntityTypeConfiguration<MonitorEndpoint>
{
    public void Configure(EntityTypeBuilder<MonitorEndpoint> builder)
    {
        builder.ToTable("monitor_endpoints");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Name)
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(x => x.Url)
            .HasMaxLength(2048)
            .IsRequired();

        builder.Property(x => x.Type)
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(x => x.Method)
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(x => x.ExpectedStatusCodes)
            .HasMaxLength(128)
            .IsRequired();

        builder.Property(x => x.Version)
            .IsRowVersion();

        builder.HasIndex(x => new { x.IsDeleted, x.IsPaused });

        builder.HasIndex(x => x.IsPublic)
            .HasFilter("is_public = true AND is_deleted = false");

        builder.HasOne(x => x.Runtime)
            .WithOne(x => x.MonitorEndpoint)
            .HasForeignKey<MonitorRuntime>(x => x.MonitorEndpointId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
