using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;

namespace PingBoard.Application.Interfaces;

public interface IAlertSender
{
    AlertChannelType ChannelType { get; }

    Task<AlertSendResult> SendAsync(AlertChannel channel, Notification notification, CancellationToken cancellationToken);
}

public sealed record AlertSendResult(bool IsSuccess, string? ErrorMessage = null, TimeSpan? RetryAfter = null);
