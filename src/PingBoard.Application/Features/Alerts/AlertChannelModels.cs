using PingBoard.Application.Features.Endpoints;
using PingBoard.Domain.Enums;

namespace PingBoard.Application.Features.Alerts;

public sealed record AlertChannelSummaryDto(
    Guid Id,
    string Name,
    AlertChannelType Type,
    string MaskedTarget,
    bool IsEnabled,
    int BoundEndpointCount,
    DateTimeOffset CreatedAt);

public sealed record UpsertAlertChannelRequest(
    string Name,
    AlertChannelType Type,
    string? TelegramBotToken = null,
    string? TelegramChatId = null,
    string? DiscordWebhookUrl = null,
    bool IsEnabled = true);

public sealed record BindEndpointChannelsRequest(IReadOnlyList<Guid> ChannelIds);

public interface IAlertChannelService
{
    Task<IReadOnlyList<AlertChannelSummaryDto>> ListAsync(CancellationToken cancellationToken);

    Task<OperationResult<AlertChannelSummaryDto>> CreateAsync(UpsertAlertChannelRequest request, CancellationToken cancellationToken);

    Task<OperationResult<AlertChannelSummaryDto>> UpdateAsync(Guid id, UpsertAlertChannelRequest request, CancellationToken cancellationToken);

    Task<OperationResult<bool>> DeleteAsync(Guid id, CancellationToken cancellationToken);

    Task<OperationResult<long>> EnqueueTestAlertAsync(Guid channelId, CancellationToken cancellationToken);

    Task<OperationResult<bool>> SetEndpointChannelsAsync(
        Guid monitorEndpointId,
        IReadOnlyList<Guid> channelIds,
        CancellationToken cancellationToken);
}
