using System.Net.Security;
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
        services.Configure<SsrfOptions>(options =>
        {
            if (bool.TryParse(configuration[SsrfOptions.AllowPrivateNetworkEnvVar], out var allowPrivate))
            {
                options.AllowPrivateNetwork = allowPrivate;
            }
        });

        services.AddSingleton<ISchedulerHeartbeat, SchedulerHeartbeat>();
        services.AddSingleton<ISecretProtector, AesGcmSecretProtector>();
        services.AddSingleton<IPasswordHasher, PasswordHasherService>();
        services.AddSingleton<SsrfSafeConnectCallback>();
        services.AddSingleton<IMonitorChecker, HttpMonitorChecker>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IMonitorEndpointService, MonitorEndpointService>();

        services.AddHttpClient(HttpMonitorChecker.StrictClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
        })
        .ConfigurePrimaryHttpMessageHandler(sp => CreateMonitorHandler(sp, ignoreTlsErrors: false));

        services.AddHttpClient(HttpMonitorChecker.InsecureTlsClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
        })
        .ConfigurePrimaryHttpMessageHandler(sp => CreateMonitorHandler(sp, ignoreTlsErrors: true));

        services.AddDbContext<PingBoardDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsAssembly(typeof(PingBoardDbContext).Assembly.FullName))
                .UseSnakeCaseNamingConvention());

        services.AddHealthChecks()
            .AddCheck<SchedulerHealthCheck>("scheduler", tags: ["live", "ready"])
            .AddNpgSql(connectionString, name: "postgresql", tags: ["ready"]);

        return services;
    }

    private static SocketsHttpHandler CreateMonitorHandler(IServiceProvider serviceProvider, bool ignoreTlsErrors)
    {
        var connectCallback = serviceProvider.GetRequiredService<SsrfSafeConnectCallback>();
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectCallback = connectCallback.ConnectAsync,
        };

        if (ignoreTlsErrors)
        {
            // Opt-in strictly for endpoints explicitly configured with IgnoreTlsErrors = true
#pragma warning disable CA5359 // Do Not Disable Certificate Validation
            handler.SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = static (_, _, _, _) => true,
            };
#pragma warning restore CA5359
        }

        return handler;
    }
}
