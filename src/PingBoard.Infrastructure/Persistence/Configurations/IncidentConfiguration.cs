using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PingBoard.Domain.Entities;

namespace PingBoard.Infrastructure.Persistence.Configurations;

public sealed class IncidentConfiguration : IEntityTypeConfiguration<Incident>
{
    public void Configure(EntityTypeBuilder<Incident> builder)
    {
        builder.ToTable("incidents");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Type)
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(x => x.ErrorType)
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(x => x.Cause)
            .HasMaxLength(500);

        // Enforce at most 1 open incident (Down OR Degraded) per endpoint at DB level
        builder.HasIndex(x => x.MonitorEndpointId)
            .IsUnique()
            .HasFilter("resolved_at IS NULL");

        builder.HasOne(x => x.MonitorEndpoint)
            .WithMany()
            .HasForeignKey(x => x.MonitorEndpointId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
