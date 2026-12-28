using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PingBoard.Domain.Entities;

namespace PingBoard.Infrastructure.Persistence.Configurations;

public sealed class CheckResultConfiguration : IEntityTypeConfiguration<CheckResult>
{
    public void Configure(EntityTypeBuilder<CheckResult> builder)
    {
        builder.ToTable("check_results");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .UseIdentityAlwaysColumn();

        builder.Property(x => x.ErrorType)
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(x => x.ErrorMessage)
            .HasMaxLength(500);

        builder.HasIndex(x => new { x.MonitorEndpointId, x.CheckedAt })
            .IsDescending(false, true);

        builder.HasIndex(x => new { x.CheckedAt, x.Id });

        builder.HasOne(x => x.MonitorEndpoint)
            .WithMany()
            .HasForeignKey(x => x.MonitorEndpointId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
