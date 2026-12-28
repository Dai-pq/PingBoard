using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PingBoard.Infrastructure.Persistence;

public sealed class PingBoardDbContextFactory : IDesignTimeDbContextFactory<PingBoardDbContext>
{
    public PingBoardDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Port=5432;Database=pingboard;Username=pingboard;Password=StrongDbPassword123!";

        var optionsBuilder = new DbContextOptionsBuilder<PingBoardDbContext>();
        optionsBuilder.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsAssembly(typeof(PingBoardDbContext).Assembly.FullName))
            .UseSnakeCaseNamingConvention();

        return new PingBoardDbContext(optionsBuilder.Options);
    }
}
