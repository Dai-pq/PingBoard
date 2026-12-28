using Microsoft.EntityFrameworkCore;
using PingBoard.Domain.Entities;

namespace PingBoard.Infrastructure.Persistence;

public sealed class PingBoardDbContext(DbContextOptions<PingBoardDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<MonitorEndpoint> MonitorEndpoints => Set<MonitorEndpoint>();

    public DbSet<MonitorRuntime> MonitorRuntimes => Set<MonitorRuntime>();

    public DbSet<CheckResult> CheckResults => Set<CheckResult>();

    public DbSet<HourlyStat> HourlyStats => Set<HourlyStat>();

    public DbSet<Incident> Incidents => Set<Incident>();

    public DbSet<AlertChannel> AlertChannels => Set<AlertChannel>();

    public DbSet<MonitorEndpointChannel> MonitorEndpointChannels => Set<MonitorEndpointChannel>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<SystemState> SystemStates => Set<SystemState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PingBoardDbContext).Assembly);
    }
}
