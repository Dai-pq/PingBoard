using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PingBoard.Domain.Entities;

namespace PingBoard.Infrastructure.Persistence.Configurations;

public sealed class MonitorRuntimeConfiguration : IEntityTypeConfiguration<MonitorRuntime>
{
    public void Configure(EntityTypeBuilder<MonitorRuntime> builder)
    {
        builder.ToTable("monitor_runtimes");
        builder.HasKey(x => x.MonitorEndpointId);

        builder.Property(x => x.State)
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(x => x.LastErrorType)
            .HasConversion<string>()
            .HasMaxLength(32);
    }
}
