using System.Globalization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using PingBoard.Infrastructure;
using PingBoard.Infrastructure.Monitoring;
using PingBoard.Infrastructure.Persistence;
using PingBoard.Web.Components;
using PingBoard.Web.Endpoints;
using PingBoard.Web.Logging;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
    .CreateBootstrapLogger();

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

    builder.Services.AddOutputCache();
    builder.Services.AddPingBoardInfrastructure(builder.Configuration);
    builder.Services.AddHostedService<BootstrapHeartbeatService>();

    builder.Services.AddRazorComponents()
        .AddInteractiveServerComponents();

    var app = builder.Build();

    var autoMigrate = builder.Configuration.GetValue("PINGBOARD_AUTO_MIGRATE", defaultValue: true);
    if (autoMigrate)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
        await dbContext.Database.MigrateAsync();
    }

    app.UseForwardedHeaders();

    if (!app.Environment.IsDevelopment())
    {
        app.UseExceptionHandler("/Error", createScopeForErrors: true);
    }

    app.UseSerilogRequestLogging();
    app.UseOutputCache();
    app.UseAntiforgery();

    app.MapStaticAssets();
    app.MapPingBoardHealthEndpoints();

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
