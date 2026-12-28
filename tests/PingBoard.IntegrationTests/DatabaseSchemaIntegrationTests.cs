using System.Net;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace PingBoard.IntegrationTests;

public sealed class PingBoardWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("pingboard_test")
        .WithUsername("pingboard")
        .WithPassword("TestPassword123!")
        .Build();

    public string ConnectionString => _postgres.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.UseSetting("PINGBOARD_AUTO_MIGRATE", "true");
        builder.UseSetting("PINGBOARD_ENCRYPTION_KEY", "MDEyMzQ1Njc4OTAxMjM0NTY3ODkwMTIzNDU2Nzg5MDE=");
        builder.UseSetting("PINGBOARD_ADMIN_EMAIL", "admin@pingboard.test");
        builder.UseSetting("PINGBOARD_ADMIN_PASSWORD", "InitialStrongPass123!");
        builder.UseSetting("PINGBOARD_LOGIN_RATE_LIMIT", "100");
        builder.UseSetting("PINGBOARD_KEYS_DIR", Path.Combine(Path.GetTempPath(), $"pingboard-keys-{Guid.NewGuid():N}"));
    }
}

[CollectionDefinition("Integration")]
public sealed class IntegrationTestCollection : ICollectionFixture<PingBoardWebApplicationFactory>;

[Collection("Integration")]
public sealed class DatabaseSchemaIntegrationTests(PingBoardWebApplicationFactory factory)
{
    [Fact]
    public async Task HealthEndpoints_ReturnOk_AfterMigrationsApply()
    {
        using var client = factory.CreateClient();

        var liveResponse = await client.GetAsync("/health/live");
        var readyResponse = await client.GetAsync("/health/ready");

        liveResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        readyResponse.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task PublicStatusPage_RendersStaticSsr_WithoutErrors()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/status");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Public Status");
    }

    [Fact]
    public async Task Incidents_PartialUniqueIndex_PreventsTwoOpenIncidentsForSameEndpoint()
    {
        using var client = factory.CreateClient(); // Ensures host startup & migrations ran
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();

        var now = DateTimeOffset.UtcNow;
        var endpoint = new MonitorEndpoint
        {
            Id = Guid.NewGuid(),
            Name = "Checkout API",
            Url = "https://api.example.com/health",
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.MonitorEndpoints.Add(endpoint);
        db.Incidents.Add(new Incident
        {
            MonitorEndpointId = endpoint.Id,
            Type = IncidentType.Down,
            StartedAt = now,
            ErrorType = ErrorType.Timeout,
            Cause = "Request timed out",
        });
        await db.SaveChangesAsync();

        db.Incidents.Add(new Incident
        {
            MonitorEndpointId = endpoint.Id,
            Type = IncidentType.Degraded,
            StartedAt = now.AddSeconds(5),
            ErrorType = ErrorType.None,
            Cause = "High latency",
        });

        var act = async () => await db.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Notification_AllowsNullableMonitorEndpointAndIncident_ForTestAlert()
    {
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();

        var now = DateTimeOffset.UtcNow;
        var channel = new AlertChannel
        {
            Id = Guid.NewGuid(),
            Name = "Ops Telegram",
            Type = AlertChannelType.Telegram,
            EncryptedConfig = "v1:dummy:nonce:cipher",
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.AlertChannels.Add(channel);

        var testNotification = new Notification
        {
            MonitorEndpointId = null,
            IncidentId = null,
            AlertChannelId = channel.Id,
            Type = NotificationType.Test,
            Status = NotificationStatus.Pending,
            NextRetryAt = now,
            PayloadJson = """{"message":"Test alert"}""",
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Notifications.Add(testNotification);
        await db.SaveChangesAsync();

        testNotification.Id.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task MonitorEndpoint_XminConcurrencyToken_DetectsStaleUpdate()
    {
        using var client = factory.CreateClient();
        var now = DateTimeOffset.UtcNow;
        var endpointId = Guid.NewGuid();

        await using (var setupScope = factory.Services.CreateAsyncScope())
        {
            var setupDb = setupScope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            setupDb.MonitorEndpoints.Add(new MonitorEndpoint
            {
                Id = endpointId,
                Name = "Payments API",
                Url = "https://pay.example.com/health",
                CreatedAt = now,
                UpdatedAt = now,
            });
            await setupDb.SaveChangesAsync();
        }

        await using var scope1 = factory.Services.CreateAsyncScope();
        await using var scope2 = factory.Services.CreateAsyncScope();
        var db1 = scope1.ServiceProvider.GetRequiredService<PingBoardDbContext>();
        var db2 = scope2.ServiceProvider.GetRequiredService<PingBoardDbContext>();

        var entity1 = await db1.MonitorEndpoints.SingleAsync(x => x.Id == endpointId);
        var entity2 = await db2.MonitorEndpoints.SingleAsync(x => x.Id == endpointId);

        entity1.Name = "Payments API v1";
        await db1.SaveChangesAsync();

        entity2.Name = "Payments API v2";
        var act = async () => await db2.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }
}
