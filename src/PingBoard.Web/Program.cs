using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PingBoard.Application.Features.Auth;
using PingBoard.Infrastructure;
using PingBoard.Infrastructure.Alerting;
using PingBoard.Infrastructure.Maintenance;
using PingBoard.Infrastructure.Monitoring;
using PingBoard.Infrastructure.Persistence;
using PingBoard.Web.Components;
using PingBoard.Web.Endpoints;
using PingBoard.Web.Logging;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
    .CreateLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((context, services, configuration) =>
        configuration
            .ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services)
            .Destructure.With<SensitiveDataDestructuringPolicy>()
            .Enrich.FromLogContext());

    // Persist Data Protection keys for auth cookies & Blazor antiforgery across restarts
    var keysDirectory = builder.Configuration["PINGBOARD_KEYS_DIR"] ?? "/app/keys";
    if (Directory.Exists(keysDirectory) || !builder.Environment.IsDevelopment())
    {
        try
        {
            Directory.CreateDirectory(keysDirectory);
            builder.Services.AddDataProtection()
                .SetApplicationName("PingBoard")
                .PersistKeysToFileSystem(new DirectoryInfo(keysDirectory));
        }
        catch (UnauthorizedAccessException)
        {
            // Fallback gracefully in local non-container environments where /app/keys is not writable
            builder.Services.AddDataProtection().SetApplicationName("PingBoard");
        }
    }
    else
    {
        builder.Services.AddDataProtection().SetApplicationName("PingBoard");
    }

    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });

    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie(options =>
        {
            options.Cookie.Name = "pingboard.auth";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.SlidingExpiration = true;
            options.ExpireTimeSpan = TimeSpan.FromHours(12);
            options.LoginPath = "/admin/login";
            options.Events = new CookieAuthenticationEvents
            {
                OnRedirectToLogin = ctx =>
                {
                    if (ctx.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
                        || ctx.Request.Path.StartsWithSegments("/metrics", StringComparison.OrdinalIgnoreCase))
                    {
                        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return Task.CompletedTask;
                    }

                    ctx.Response.Redirect(ctx.RedirectUri);
                    return Task.CompletedTask;
                },
            };
        });

    builder.Services.AddAuthorization();

    var loginRateLimit = builder.Configuration.GetValue("PINGBOARD_LOGIN_RATE_LIMIT", defaultValue: 10);
    var publicStatusRateLimit = builder.Configuration.GetValue("PINGBOARD_PUBLIC_STATUS_RATE_LIMIT", defaultValue: 60);
    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.AddPolicy(AuthEndpoints.LoginRateLimitPolicy, context =>
            RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = loginRateLimit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
        options.AddPolicy(PublicStatusEndpoints.PublicStatusRateLimitPolicy, context =>
            RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = publicStatusRateLimit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
    });

    builder.Services.AddOutputCache();
    builder.Services.AddPingBoardInfrastructure(builder.Configuration);
    builder.Services.AddHostedService<SchedulerService>();
    builder.Services.AddHostedService<WorkerPoolService>();
    builder.Services.AddHostedService<BatchWriterService>();
    builder.Services.AddHostedService<NotificationDispatcherService>();
    builder.Services.AddHostedService<SslCertificateCheckService>();
    builder.Services.AddHostedService<HourlyRollupService>();
    builder.Services.AddHostedService<DataRetentionService>();
    builder.Services.AddHostedService<SchedulerWatchdogService>();

    builder.Services.AddRazorComponents()
        .AddInteractiveServerComponents();

    var app = builder.Build();

    var autoMigrate = builder.Configuration.GetValue("PINGBOARD_AUTO_MIGRATE", defaultValue: true);
    if (autoMigrate)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
        await dbContext.Database.MigrateAsync();

        var authService = scope.ServiceProvider.GetRequiredService<IAuthService>();
        await authService.SeedInitialAdminAsync(
            builder.Configuration["PINGBOARD_ADMIN_EMAIL"],
            builder.Configuration["PINGBOARD_ADMIN_PASSWORD"],
            CancellationToken.None);
    }

    app.UseForwardedHeaders();

    if (!app.Environment.IsDevelopment())
    {
        app.UseExceptionHandler("/Error", createScopeForErrors: true);
    }

    app.UseSerilogRequestLogging();
    app.UseRateLimiter();
    app.UseAuthentication();
    app.UseAuthorization();

    // Enforce password change on first login before accessing other admin/api endpoints
    app.Use(async (context, next) =>
    {
        if (context.User.Identity?.IsAuthenticated == true
            && string.Equals(context.User.FindFirst(AuthEndpoints.MustChangePasswordClaim)?.Value, "true", StringComparison.OrdinalIgnoreCase))
        {
            var path = context.Request.Path;
            var isAllowed = path.StartsWithSegments("/api/auth", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/admin/change-password", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/admin/login", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/status", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/_framework", StringComparison.OrdinalIgnoreCase);

            if (!isAllowed)
            {
                if (path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new { error = "Password change required.", code = "MustChangePassword" });
                    return;
                }

                context.Response.Redirect("/admin/change-password");
                return;
            }
        }

        await next();
    });

    app.UseOutputCache();
    app.UseAntiforgery();

    app.MapStaticAssets();
    app.MapPingBoardHealthEndpoints();
    app.MapPingBoardAuthEndpoints();
    app.MapPingBoardMonitorEndpoints();
    app.MapPingBoardAlertChannelEndpoints();
    app.MapPingBoardDashboardEndpoints();
    app.MapPingBoardPublicStatusEndpoints();
    app.MapPingBoardMetricsEndpoints();

    app.MapRazorComponents<App>()
        .AddInteractiveServerRenderMode();

    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "PingBoard terminated unexpectedly.");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}

public partial class Program;
