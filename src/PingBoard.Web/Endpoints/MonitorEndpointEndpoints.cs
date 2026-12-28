using PingBoard.Application.Features.Endpoints;
using PingBoard.Application.Features.Stats;

namespace PingBoard.Web.Endpoints;

public static class MonitorEndpointEndpoints
{
    public static IEndpointRouteBuilder MapPingBoardMonitorEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/endpoints").RequireAuthorization();

        group.MapGet("/", HandleListAsync);
        group.MapGet("/{id:guid}", HandleGetByIdAsync);
        group.MapGet("/{id:guid}/stats", HandleGetStatsAsync);
        group.MapPost("/", HandleCreateAsync);
        group.MapPut("/{id:guid}", HandleUpdateAsync);
        group.MapPost("/{id:guid}/pause", HandlePauseAsync);
        group.MapPost("/{id:guid}/resume", HandleResumeAsync);
        group.MapDelete("/{id:guid}", HandleDeleteAsync);

        return endpoints;
    }

    private static async Task<IResult> HandleListAsync(IMonitorEndpointService service, CancellationToken ct)
        => Results.Ok(await service.ListAsync(ct));

    private static async Task<IResult> HandleGetByIdAsync(Guid id, IMonitorEndpointService service, CancellationToken ct)
    {
        var item = await service.GetByIdAsync(id, ct);
        return item is null ? Results.NotFound() : Results.Ok(item);
    }

    private static async Task<IResult> HandleGetStatsAsync(Guid id, IEndpointStatsService service, CancellationToken ct)
    {
        var stats = await service.GetStatsAsync(id, ct);
        return stats is null ? Results.NotFound() : Results.Ok(stats);
    }

    private static async Task<IResult> HandleCreateAsync(
        UpsertMonitorEndpointRequest request,
        IMonitorEndpointService service,
        CancellationToken ct)
    {
        var result = await service.CreateAsync(request, ct);
        return MapResult(result, created: true);
    }

    private static async Task<IResult> HandleUpdateAsync(
        Guid id,
        UpsertMonitorEndpointRequest request,
        IMonitorEndpointService service,
        CancellationToken ct)
    {
        var result = await service.UpdateAsync(id, request, ct);
        return MapResult(result, created: false);
    }

    private static async Task<IResult> HandlePauseAsync(Guid id, IMonitorEndpointService service, CancellationToken ct)
        => MapBoolResult(await service.SetPausedAsync(id, isPaused: true, ct));

    private static async Task<IResult> HandleResumeAsync(Guid id, IMonitorEndpointService service, CancellationToken ct)
        => MapBoolResult(await service.SetPausedAsync(id, isPaused: false, ct));

    private static async Task<IResult> HandleDeleteAsync(Guid id, IMonitorEndpointService service, CancellationToken ct)
        => MapBoolResult(await service.SoftDeleteAsync(id, ct));

    private static IResult MapResult(OperationResult<MonitorEndpointDetailDto> result, bool created) =>
        result.Status switch
        {
            OperationStatus.Success when created => Results.Created($"/api/endpoints/{result.Value!.Id}", result.Value),
            OperationStatus.Success => Results.Ok(result.Value),
            OperationStatus.ValidationError => Results.BadRequest(new { error = result.ErrorMessage }),
            OperationStatus.NotFound => Results.NotFound(new { error = result.ErrorMessage }),
            OperationStatus.ConcurrencyConflict => Results.Conflict(new { error = result.ErrorMessage }),
            _ => Results.StatusCode(StatusCodes.Status500InternalServerError),
        };

    private static IResult MapBoolResult(OperationResult<bool> result) =>
        result.Status switch
        {
            OperationStatus.Success => Results.NoContent(),
            OperationStatus.NotFound => Results.NotFound(new { error = result.ErrorMessage }),
            _ => Results.BadRequest(new { error = result.ErrorMessage }),
        };
}
