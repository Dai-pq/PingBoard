using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using PingBoard.Application.Features.Auth;
using PingBoard.Domain.Entities;

namespace PingBoard.Web.Endpoints;

public static class AuthEndpoints
{
    public const string MustChangePasswordClaim = "must_change_password";
    public const string LoginRateLimitPolicy = "auth-login";

    public static IEndpointRouteBuilder MapPingBoardAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/auth");

        group.MapPost("/login", HandleLoginAsync).RequireRateLimiting(LoginRateLimitPolicy);
        group.MapPost("/change-password", HandleChangePasswordAsync).RequireAuthorization();
        group.MapPost("/logout", HandleLogoutAsync).RequireAuthorization();
        group.MapGet("/me", HandleMe).RequireAuthorization();

        return endpoints;
    }

    private static async Task<IResult> HandleLoginAsync(
        LoginRequest request,
        IAuthService authService,
        HttpContext httpContext,
        CancellationToken ct)
    {
        var result = await authService.AuthenticateAsync(request.Email, request.Password, ct);

        if (result.Outcome == LoginOutcome.LockedOut)
        {
            return Results.Json(
                new { error = "Account temporarily locked due to repeated failed attempts.", lockoutEndAt = result.LockoutEndAt },
                statusCode: StatusCodes.Status423Locked);
        }

        if (result.User is null || result.Outcome == LoginOutcome.InvalidCredentials)
        {
            return Results.Unauthorized();
        }

        await SignInUserAsync(httpContext, result.User);

        return Results.Ok(new
        {
            userId = result.User.Id,
            email = result.User.Email,
            mustChangePassword = result.User.MustChangePassword,
        });
    }

    private static async Task<IResult> HandleChangePasswordAsync(
        ChangePasswordRequest request,
        IAuthService authService,
        HttpContext httpContext,
        CancellationToken ct)
    {
        var userIdClaim = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdClaim, out var userId))
        {
            return Results.Unauthorized();
        }

        var result = await authService.ChangePasswordAsync(userId, request.CurrentPassword, request.NewPassword, ct);
        if (result.Outcome != ChangePasswordOutcome.Success)
        {
            return Results.BadRequest(new { error = result.ErrorMessage, code = result.Outcome.ToString() });
        }

        var email = httpContext.User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
        await SignInUserAsync(httpContext, new User
        {
            Id = userId,
            Email = email,
            MustChangePassword = false,
        });

        return Results.Ok(new { mustChangePassword = false });
    }

    private static Task HandleLogoutAsync(HttpContext httpContext)
        => httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

    private static IResult HandleMe(HttpContext httpContext)
    {
        var userId = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var email = httpContext.User.FindFirstValue(ClaimTypes.Email);
        var mustChange = string.Equals(
            httpContext.User.FindFirstValue(MustChangePasswordClaim),
            "true",
            StringComparison.OrdinalIgnoreCase);

        return Results.Ok(new { userId, email, mustChangePassword = mustChange });
    }

    private static Task SignInUserAsync(HttpContext httpContext, User user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Name, user.Email),
            new(MustChangePasswordClaim, user.MustChangePassword ? "true" : "false"),
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        return httpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            new AuthenticationProperties { IsPersistent = true });
    }

    public sealed record LoginRequest(string Email, string Password);

    public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
}
