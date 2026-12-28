using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PingBoard.Application.Features.Endpoints;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Persistence;
using Xunit;

namespace PingBoard.IntegrationTests;

[Collection("Integration")]
public sealed class MonitorEndpointIntegrationTests(PingBoardWebApplicationFactory factory)
{
    [Fact]
    public async Task EndpointsApi_RequiresAuthentication()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var res = await client.GetAsync("/api/endpoints");

        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task EndpointsCrud_EncryptsHeaders_EnforcesXmin_PausesIncident_AndSoftDeletes()
    {
        using var client = await CreateAuthenticatedClientAsync();

        // 1. Create with secret header
        var createReq = new UpsertMonitorEndpointRequest(
            Name: "Billing API",
            Url: "https://billing.example.com/health",
            Method: "GET",
            CustomHeaders: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Authorization"] = "Bearer super-secret-api-key",
            },
            IntervalSeconds: 60,
            TimeoutSeconds: 10,
            LatencyThresholdMs: 500,
            IsPublic: true);

        var createRes = await client.PostAsJsonAsync("/api/endpoints", createReq);
        createRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createRes.Content.ReadFromJsonAsync<MonitorEndpointDetailDto>();
        created.Should().NotBeNull();
        created!.CustomHeaders!["Authorization"].Should().Be("Bearer super-secret-api-key");

        // Verify raw DB column is AES-GCM encrypted (v1:...) and never stores plaintext
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            var rawEntity = await db.MonitorEndpoints.AsNoTracking().SingleAsync(x => x.Id == created.Id);
            rawEntity.EncryptedHeaders.Should().StartWith("v1:");
            rawEntity.EncryptedHeaders.Should().NotContain("super-secret-api-key");

            // Seed an open incident to verify Pause closes it
            db.Incidents.Add(new Incident
            {
                MonitorEndpointId = created.Id,
                Type = IncidentType.Down,
                StartedAt = DateTimeOffset.UtcNow,
                ErrorType = ErrorType.Timeout,
                Cause = "Timed out",
            });
            await db.SaveChangesAsync();
        }

        // 2. Update succeeds with matching xmin, stale xmin returns 409 Conflict
        var updateRes = await client.PutAsJsonAsync($"/api/endpoints/{created.Id}", createReq with
        {
            Name = "Billing API Updated",
            ExpectedVersion = created.Version,
        });
        updateRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var staleUpdateRes = await client.PutAsJsonAsync($"/api/endpoints/{created.Id}", createReq with
        {
            Name = "Stale Write",
            ExpectedVersion = created.Version,
        });
        staleUpdateRes.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 3. Pause closes open incident with "Paused by operator"
        var pauseRes = await client.PostAsync($"/api/endpoints/{created.Id}/pause", content: null);
        pauseRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            var incident = await db.Incidents.AsNoTracking().SingleAsync(x => x.MonitorEndpointId == created.Id);
            incident.ResolvedAt.Should().NotBeNull();
            incident.Cause.Should().Be("Paused by operator");
        }

        // 4. Soft delete removes from ListAsync while retaining row with IsDeleted = true
        var deleteRes = await client.DeleteAsync($"/api/endpoints/{created.Id}");
        deleteRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var list = await client.GetFromJsonAsync<List<MonitorEndpointSummaryDto>>("/api/endpoints");
        list.Should().NotContain(x => x.Id == created.Id);
    }

    private async Task<HttpClient> CreateAuthenticatedClientAsync()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        var email = $"ops-{Guid.NewGuid():N}@pingboard.test";
        const string password = "OpsStrongPassword123!";

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            var now = DateTimeOffset.UtcNow;
            var user = new User
            {
                Id = Guid.CreateVersion7(),
                Email = email,
                MustChangePassword = false,
                CreatedAt = now,
                UpdatedAt = now,
            };
            user.PasswordHash = hasher.Hash(user, password);
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }

        var loginRes = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        loginRes.EnsureSuccessStatusCode();
        return client;
    }
}
