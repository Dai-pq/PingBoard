using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PingBoard.Application.Features.Auth;
using PingBoard.Application.Features.Endpoints;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;
using PingBoard.Infrastructure.Monitoring;
using PingBoard.Infrastructure.Persistence;
using PingBoard.Infrastructure.Security;

namespace PingBoard.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddPingBoardInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Connection string 'Default' is not configured.");

        services.AddSingleton(TimeProvider.System);
        services.Configure<SchedulerOptions>(configuration.GetSection(SchedulerOptions.SectionName));
        services.Configure<EncryptionOptions>(options =>
        {
            options.Key = configuration[EncryptionOptions.EnvVarName] ?? string.Empty;
        });

        services.AddSingleton<ISchedulerHeartbeat, SchedulerHeartbeat>();
        services.AddSingleton<ISecretProtector, AesGcmSecretProtector>();
        services.AddSingleton<IPasswordHasher, PasswordHasherService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IMonitorEndpointService, MonitorEndpointService>();

        services.AddDbContext<PingBoardDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsAssembly(typeof(PingBoardDbContext).Assembly.FullName))
                .UseSnakeCaseNamingConvention());

        services.AddHealthChecks()
            .AddCheck<SchedulerHealthCheck>("scheduler", tags: ["live", "ready"])
            .AddNpgSql(connectionString, name: "postgresql", tags: ["ready"]);

        return services;
    }
}
