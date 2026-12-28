using PingBoard.Application.Features.Dashboard;

namespace PingBoard.Web.Endpoints;

public static class DashboardEndpoints
{
    public static IEndpointRouteBuilder MapPingBoardDashboardEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/dashboard").RequireAuthorization();

        group.MapGet("/overview", HandleOverviewAsync);
        group.MapGet("/endpoints/{id:guid}/history", HandleHistoryAsync);

        return endpoints;
    }

    private static async Task<IResult> HandleOverviewAsync(IDashboardQueryService service, CancellationToken ct)
        => Results.Ok(await service.GetOverviewAsync(ct));

    private static async Task<IResult> HandleHistoryAsync(
        Guid id,
        int? maxPoints,
        IDashboardQueryService service,
        CancellationToken ct)
        => Results.Ok(await service.GetRecentHistoryAsync(id, maxPoints ?? 300, ct));
}
