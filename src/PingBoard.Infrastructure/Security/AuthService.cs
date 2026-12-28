using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PingBoard.Application.Features.Auth;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;
using PingBoard.Infrastructure.Persistence;

namespace PingBoard.Infrastructure.Security;

public sealed class AuthService(
    PingBoardDbContext dbContext,
    IPasswordHasher passwordHasher,
    TimeProvider timeProvider,
    ILogger<AuthService> logger) : IAuthService
{
    public const int MaxFailedAttempts = 5;
    public const int MinPasswordLength = 10;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    public async Task SeedInitialAdminAsync(string? email, string? password, CancellationToken cancellationToken)
    {
        if (await dbContext.Users.AsNoTracking().AnyAsync(cancellationToken))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("No users exist and PINGBOARD_ADMIN_EMAIL / PINGBOARD_ADMIN_PASSWORD are not set.");
            return;
        }

        var normalizedEmail = NormalizeEmail(email);
        var now = timeProvider.GetUtcNow();
        var admin = new User
        {
            Id = Guid.CreateVersion7(),
            Email = normalizedEmail,
            MustChangePassword = true,
            FailedLoginCount = 0,
            CreatedAt = now,
            UpdatedAt = now,
        };
        admin.PasswordHash = passwordHasher.Hash(admin, password);

        dbContext.Users.Add(admin);
        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Seeded initial admin user {Email} (password change required on first login).", normalizedEmail);
    }

    public async Task<LoginResult> AuthenticateAsync(string email, string password, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
        {
            return new LoginResult(LoginOutcome.InvalidCredentials);
        }

        var normalizedEmail = NormalizeEmail(email);
        var user = await dbContext.Users
            .SingleOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

        if (user is null)
        {
            return new LoginResult(LoginOutcome.InvalidCredentials);
        }

        var now = timeProvider.GetUtcNow();
        if (user.LockoutEndAt.HasValue && user.LockoutEndAt.Value > now)
        {
            return new LoginResult(LoginOutcome.LockedOut, LockoutEndAt: user.LockoutEndAt);
        }

        var verifyResult = passwordHasher.Verify(user, user.PasswordHash, password);
        if (verifyResult == PasswordVerifyResult.Failed)
        {
            user.FailedLoginCount++;
            user.UpdatedAt = now;

            if (user.FailedLoginCount >= MaxFailedAttempts)
            {
                user.LockoutEndAt = now.Add(LockoutDuration);
                user.FailedLoginCount = 0;
                await dbContext.SaveChangesAsync(cancellationToken);

                logger.LogWarning("Account {Email} locked until {LockoutEndAt:O} after repeated failed logins.", normalizedEmail, user.LockoutEndAt);
                return new LoginResult(LoginOutcome.LockedOut, LockoutEndAt: user.LockoutEndAt);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            return new LoginResult(LoginOutcome.InvalidCredentials);
        }

        user.FailedLoginCount = 0;
        user.LockoutEndAt = null;
        user.UpdatedAt = now;

        if (verifyResult == PasswordVerifyResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.Hash(user, password);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var outcome = user.MustChangePassword
            ? LoginOutcome.MustChangePassword
            : LoginOutcome.Success;

        return new LoginResult(outcome, user);
    }

    public async Task<ChangePasswordResult> ChangePasswordAsync(
        Guid userId,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < MinPasswordLength)
        {
            return new ChangePasswordResult(
                ChangePasswordOutcome.WeakPassword,
                $"Password must be at least {MinPasswordLength} characters long.");
        }

        if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
        {
            return new ChangePasswordResult(
                ChangePasswordOutcome.WeakPassword,
                "New password must differ from current password.");
        }

        var user = await dbContext.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return new ChangePasswordResult(ChangePasswordOutcome.UserNotFound, "User not found.");
        }

        if (passwordHasher.Verify(user, user.PasswordHash, currentPassword) == PasswordVerifyResult.Failed)
        {
            return new ChangePasswordResult(ChangePasswordOutcome.InvalidCurrentPassword, "Current password is incorrect.");
        }

        user.PasswordHash = passwordHasher.Hash(user, newPassword);
        user.MustChangePassword = false;
        user.FailedLoginCount = 0;
        user.LockoutEndAt = null;
        user.UpdatedAt = timeProvider.GetUtcNow();

        await dbContext.SaveChangesAsync(cancellationToken);
        return new ChangePasswordResult(ChangePasswordOutcome.Success);
    }

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
