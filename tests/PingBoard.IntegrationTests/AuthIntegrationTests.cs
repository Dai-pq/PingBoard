using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;
using PingBoard.Infrastructure.Persistence;
using Xunit;

namespace PingBoard.IntegrationTests;

public sealed class AuthIntegrationTests(PingBoardWebApplicationFactory factory)
    : IClassFixture<PingBoardWebApplicationFactory>
{
    [Fact]
    public async Task Login_FirstLoginRequiresPasswordChange_AndAllowsChangingPassword()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        var loginRes = await client.PostAsJsonAsync("/api/auth/login", new
        {
            email = "admin@pingboard.test",
            password = "InitialStrongPass123!",
        });

        loginRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var loginJson = await loginRes.Content.ReadFromJsonAsync<JsonElement>();
        loginJson.GetProperty("mustChangePassword").GetBoolean().Should().BeTrue();

        // While mustChangePassword is true, accessing /admin/monitors redirects to /admin/change-password
        var blockedAdminRes = await client.GetAsync("/admin/monitors");
        blockedAdminRes.StatusCode.Should().Be(HttpStatusCode.Redirect);
        blockedAdminRes.Headers.Location?.ToString().Should().Be("/admin/change-password");

        // Change password
        var changeRes = await client.PostAsJsonAsync("/api/auth/change-password", new
        {
            currentPassword = "InitialStrongPass123!",
            newPassword = "UpdatedSuperStrong456!",
        });
        changeRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // /api/auth/me now reports mustChangePassword = false
        var meRes = await client.GetAsync("/api/auth/me");
        meRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var meJson = await meRes.Content.ReadFromJsonAsync<JsonElement>();
        meJson.GetProperty("mustChangePassword").GetBoolean().Should().BeFalse();

        // Logout invalidates session
        var logoutRes = await client.PostAsync("/api/auth/logout", content: null);
        logoutRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var afterLogoutMe = await client.GetAsync("/api/auth/me");
        afterLogoutMe.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_AfterFiveFailedAttempts_LocksAccountForFifteenMinutes()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

        var lockEmail = $"locktest-{Guid.NewGuid():N}@pingboard.test";
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            var now = DateTimeOffset.UtcNow;
            var user = new User
            {
                Id = Guid.CreateVersion7(),
                Email = lockEmail,
                MustChangePassword = false,
                CreatedAt = now,
                UpdatedAt = now,
            };
            user.PasswordHash = hasher.Hash(user, "CorrectPassword123!");
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }

        for (var i = 0; i < 4; i++)
        {
            var failRes = await client.PostAsJsonAsync("/api/auth/login", new { email = lockEmail, password = "WrongPassword!" });
            failRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 5th attempt triggers lockout (423 Locked)
        var fifthRes = await client.PostAsJsonAsync("/api/auth/login", new { email = lockEmail, password = "WrongPassword!" });
        fifthRes.StatusCode.Should().Be(HttpStatusCode.Locked);

        // Even correct password is rejected while locked
        var lockedRes = await client.PostAsJsonAsync("/api/auth/login", new { email = lockEmail, password = "CorrectPassword123!" });
        lockedRes.StatusCode.Should().Be(HttpStatusCode.Locked);
    }
}
