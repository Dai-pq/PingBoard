using System.Net.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PingBoard.Application.Features.Alerts;
using PingBoard.Application.Features.Auth;
using PingBoard.Application.Features.Dashboard;
using PingBoard.Application.Features.Endpoints;
using PingBoard.Application.Features.PublicStatus;
using PingBoard.Application.Features.Stats;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;
using PingBoard.Infrastructure.Alerting;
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
        services.Configure<EncryptionOptions>(options =>
        {
            options.Key = configuration[EncryptionOptions.EnvVarName] ?? string.Empty;
        });

        services.AddSingleton<ISecretProtector, AesGcmSecretProtector>();
        services.AddSingleton<IPasswordHasher, PasswordHasherService>();
        services.AddMonitoringServices(configuration);
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IMonitorEndpointService, MonitorEndpointService>();
        services.AddScoped<IAlertChannelService, AlertChannelService>();
        services.AddScoped<IDashboardQueryService, DashboardQueryService>();
        services.AddScoped<IEndpointStatsService, EndpointStatsService>();
        services.AddScoped<IPublicStatusService, PublicStatusService>();
        services.AddSingleton<IAlertSender, TelegramAlertSender>();
        services.AddSingleton<IAlertSender, DiscordAlertSender>();
        services.AddHttpClient(TelegramAlertSender.ClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        services.AddDbContext<PingBoardDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsAssembly(typeof(PingBoardDbContext).Assembly.FullName))
                .UseSnakeCaseNamingConvention());

        services.AddHealthChecks()
            .AddCheck<SchedulerHealthCheck>("scheduler", tags: ["live", "ready"])
            .AddNpgSql(connectionString, name: "postgresql", tags: ["ready"]);

        return services;
    }

    private static IServiceCollection AddMonitoringServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<SchedulerOptions>(configuration.GetSection(SchedulerOptions.SectionName));
        services.PostConfigure<SchedulerOptions>(options =>
        {
            if (int.TryParse(
                configuration["PINGBOARD_WORKER_COUNT"],
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out var workerCount) && workerCount > 0)
            {
                options.WorkerCount = workerCount;
            }
        });

        services.Configure<SsrfOptions>(options =>
        {
            if (bool.TryParse(configuration[SsrfOptions.AllowPrivateNetworkEnvVar], out var allowPrivate))
            {
                options.AllowPrivateNetwork = allowPrivate;
            }
        });

        services.Configure<CanaryOptions>(options =>
        {
            if (bool.TryParse(configuration[CanaryOptions.EnabledEnvVar], out var enabled))
            {
                options.Enabled = enabled;
            }

            var targets = configuration[CanaryOptions.TargetsEnvVar];
            if (!string.IsNullOrWhiteSpace(targets))
            {
                options.Targets = targets;
            }
        });

        services.AddSingleton<ISchedulerHeartbeat, SchedulerHeartbeat>();
        services.AddSingleton<MonitoringMetrics>();
        services.AddSingleton<MonitoringChannels>();
        services.AddSingleton<MonitorSchedulerEngine>();
        services.AddSingleton<IMonitorScheduleNotifier>(sp => sp.GetRequiredService<MonitorSchedulerEngine>());
        services.AddSingleton<IMonitorEventPublisher, MonitorEventPublisher>();
        services.AddSingleton<ICanaryProbe, TcpCanaryProbe>();
        services.AddSingleton<CanaryOutageGuard>();
        services.AddSingleton<SsrfSafeConnectCallback>();
        services.AddSingleton<SslCertificateProbe>();
        services.AddSingleton<SslCheckTrigger>();
        services.AddSingleton<ISslCheckTrigger>(sp => sp.GetRequiredService<SslCheckTrigger>());
        services.AddSingleton<IMonitorChecker, HttpMonitorChecker>();

        return services.AddMonitorHttpClients();
    }

    private static IServiceCollection AddMonitorHttpClients(this IServiceCollection services)
    {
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
