using PingBoard.Application.Features.PublicStatus;

namespace PingBoard.Web.Endpoints;

public static class PublicStatusEndpoints
{
    public const string PublicStatusRateLimitPolicy = "public-status";

    public static IEndpointRouteBuilder MapPingBoardPublicStatusEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/public/status", HandleGetPublicStatusAsync)
            .CacheOutput(policy => policy.Expire(TimeSpan.FromSeconds(30)))
            .RequireRateLimiting(PublicStatusRateLimitPolicy);

        return endpoints;
    }

    private static async Task<IResult> HandleGetPublicStatusAsync(
        IPublicStatusService service,
        CancellationToken ct)
        => Results.Ok(await service.GetStatusAsync(ct));
}
