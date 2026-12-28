using PingBoard.Domain.Entities;

namespace PingBoard.Application.Features.Auth;

public enum LoginOutcome
{
    Success = 0,
    MustChangePassword = 1,
    InvalidCredentials = 2,
    LockedOut = 3,
}

public sealed record LoginResult(
    LoginOutcome Outcome,
    User? User = null,
    DateTimeOffset? LockoutEndAt = null);

public enum ChangePasswordOutcome
{
    Success = 0,
    UserNotFound = 1,
    InvalidCurrentPassword = 2,
    WeakPassword = 3,
}

public sealed record ChangePasswordResult(ChangePasswordOutcome Outcome, string? ErrorMessage = null);

public interface IAuthService
{
    Task SeedInitialAdminAsync(string? email, string? password, CancellationToken cancellationToken);

    Task<LoginResult> AuthenticateAsync(string email, string password, CancellationToken cancellationToken);

    Task<ChangePasswordResult> ChangePasswordAsync(
        Guid userId,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken);
}
