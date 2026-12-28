using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PingBoard.Domain.Entities;

namespace PingBoard.Infrastructure.Persistence.Configurations;

public sealed class SystemStateConfiguration : IEntityTypeConfiguration<SystemState>
{
    public void Configure(EntityTypeBuilder<SystemState> builder)
    {
        builder.ToTable("system_states");
        builder.HasKey(x => x.Key);

        builder.Property(x => x.Key)
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(x => x.Value)
            .IsRequired();
    }
}
