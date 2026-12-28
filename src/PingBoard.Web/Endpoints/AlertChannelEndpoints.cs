using PingBoard.Application.Features.Alerts;
using PingBoard.Application.Features.Endpoints;

namespace PingBoard.Web.Endpoints;

public static class AlertChannelEndpoints
{
    public static IEndpointRouteBuilder MapPingBoardAlertChannelEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/channels").RequireAuthorization();

        group.MapGet("/", HandleListAsync);
        group.MapPost("/", HandleCreateAsync);
        group.MapPut("/{id:guid}", HandleUpdateAsync);
        group.MapDelete("/{id:guid}", HandleDeleteAsync);
        group.MapPost("/{id:guid}/test", HandleTestAsync);

        endpoints.MapPut("/api/endpoints/{endpointId:guid}/channels", HandleBindEndpointChannelsAsync)
            .RequireAuthorization();

        return endpoints;
    }

    private static async Task<IResult> HandleListAsync(IAlertChannelService service, CancellationToken ct)
        => Results.Ok(await service.ListAsync(ct));

    private static async Task<IResult> HandleCreateAsync(
        UpsertAlertChannelRequest request,
        IAlertChannelService service,
        CancellationToken ct)
    {
        var result = await service.CreateAsync(request, ct);
        return result.Status switch
        {
            OperationStatus.Success => Results.Created($"/api/channels/{result.Value!.Id}", result.Value),
            OperationStatus.ValidationError => Results.BadRequest(new { error = result.ErrorMessage }),
            _ => Results.StatusCode(StatusCodes.Status500InternalServerError),
        };
    }

    private static async Task<IResult> HandleUpdateAsync(
        Guid id,
        UpsertAlertChannelRequest request,
        IAlertChannelService service,
        CancellationToken ct)
    {
        var result = await service.UpdateAsync(id, request, ct);
        return result.Status switch
        {
            OperationStatus.Success => Results.Ok(result.Value),
            OperationStatus.ValidationError => Results.BadRequest(new { error = result.ErrorMessage }),
            OperationStatus.NotFound => Results.NotFound(new { error = result.ErrorMessage }),
            _ => Results.StatusCode(StatusCodes.Status500InternalServerError),
        };
    }

    private static async Task<IResult> HandleDeleteAsync(Guid id, IAlertChannelService service, CancellationToken ct)
    {
        var result = await service.DeleteAsync(id, ct);
        return result.Status == OperationStatus.Success
            ? Results.NoContent()
            : Results.NotFound(new { error = result.ErrorMessage });
    }

    private static async Task<IResult> HandleTestAsync(Guid id, IAlertChannelService service, CancellationToken ct)
    {
        var result = await service.EnqueueTestAlertAsync(id, ct);
        return result.Status == OperationStatus.Success
            ? Results.Accepted(value: new { notificationId = result.Value })
            : Results.NotFound(new { error = result.ErrorMessage });
    }

    private static async Task<IResult> HandleBindEndpointChannelsAsync(
        Guid endpointId,
        BindEndpointChannelsRequest request,
        IAlertChannelService service,
        CancellationToken ct)
    {
        var result = await service.SetEndpointChannelsAsync(endpointId, request.ChannelIds ?? [], ct);
        return result.Status == OperationStatus.Success
            ? Results.NoContent()
            : Results.NotFound(new { error = result.ErrorMessage });
    }
}
