using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PingBoard.Application.Features.PublicStatus;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Persistence;
using Xunit;

namespace PingBoard.IntegrationTests;

[Collection("Integration")]
public sealed class PublicStatusAndMetricsIntegrationTests(PingBoardWebApplicationFactory factory)
{
    [Fact]
    public async Task PublicStatus_OnlyExposesPublicServiceNames_NeverLeaksInternalUrlsOrPrivateServices()
    {
        var now = DateTimeOffset.UtcNow;
        var publicId = Guid.CreateVersion7();
        var privateId = Guid.CreateVersion7();
        var publicName = $"Public Storefront {Guid.NewGuid():N}";
        var privateName = $"Secret Internal Admin {Guid.NewGuid():N}";
        var internalUrl = "https://internal-secret-host.corp.local/health?token=secret123";

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            db.MonitorEndpoints.AddRange(
                new MonitorEndpoint
                {
                    Id = publicId,
                    Name = publicName,
                    Url = internalUrl,
                    IsPublic = true,
                    CreatedAt = now,
                    UpdatedAt = now,
                    Runtime = new MonitorRuntime { MonitorEndpointId = publicId, State = MonitorState.Up, LastCheckedAt = now, UpdatedAt = now },
                },
                new MonitorEndpoint
                {
                    Id = privateId,
                    Name = privateName,
                    Url = "https://private-db-proxy.local/status",
                    IsPublic = false,
                    CreatedAt = now,
                    UpdatedAt = now,
                    Runtime = new MonitorRuntime { MonitorEndpointId = privateId, State = MonitorState.Down, LastCheckedAt = now, UpdatedAt = now },
                });
            await db.SaveChangesAsync();
        }

        // Use a fresh WebHostBuilder instance so OutputCache doesn't return stale pre-insert snapshot
        await using var freshFactory = factory.WithWebHostBuilder(_ => { });
        using var client = freshFactory.CreateClient();

        var apiResponse = await client.GetAsync("/api/public/status");
        apiResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var rawJson = await apiResponse.Content.ReadAsStringAsync();

        rawJson.Should().Contain(publicName);
        rawJson.Should().NotContain(privateName);
        rawJson.Should().NotContain("internal-secret-host.corp.local");
        rawJson.Should().NotContain("secret123");

        var dto = await apiResponse.Content.ReadFromJsonAsync<PublicStatusPageDto>();
        dto.Should().NotBeNull();
        dto!.Services.Should().Contain(s => s.Name == publicName && s.State == MonitorState.Up);

        var htmlResponse = await client.GetAsync("/status");
        htmlResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await htmlResponse.Content.ReadAsStringAsync();
        html.Should().Contain(publicName);
        html.Should().NotContain(privateName);
        html.Should().NotContain("internal-secret-host.corp.local");
        html.Should().Contain("http-equiv=\"refresh\"");
    }

    [Fact]
    public async Task MetricsEndpoint_RequiresAuthentication_AndExposesPrometheusMetrics()
    {
        using var unauthClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });

        var unauthResponse = await unauthClient.GetAsync("/metrics");
        unauthResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Create an authenticated admin client and scrape /metrics
        using var authClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        var email = $"metrics-{Guid.NewGuid():N}@pingboard.test";
        const string password = "MetricsStrongPassword123!";
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            var now = DateTimeOffset.UtcNow;
            var user = new User { Id = Guid.CreateVersion7(), Email = email, MustChangePassword = false, CreatedAt = now, UpdatedAt = now };
            user.PasswordHash = hasher.Hash(user, password);
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }

        var loginRes = await authClient.PostAsJsonAsync("/api/auth/login", new { email, password });
        loginRes.EnsureSuccessStatusCode();

        var metricsRes = await authClient.GetAsync("/metrics");
        metricsRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var text = await metricsRes.Content.ReadAsStringAsync();

        text.Should().Contain("pingboard_skipped_inflight_total");
        text.Should().Contain("pingboard_job_channel_depth");
        text.Should().Contain("pingboard_result_channel_depth");
        text.Should().Contain("pingboard_outbox_pending");
        text.Should().Contain("pingboard_local_outage_active");
        text.Should().Contain("pingboard_scheduler_heartbeat_age_seconds");
    }
}
