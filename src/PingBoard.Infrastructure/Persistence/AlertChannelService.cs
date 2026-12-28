using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PingBoard.Application.Features.Alerts;
using PingBoard.Application.Features.Endpoints;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Alerting;

namespace PingBoard.Infrastructure.Persistence;

public sealed record DiscordChannelConfig(string WebhookUrl);

public sealed class AlertChannelService(
    PingBoardDbContext dbContext,
    ISecretProtector secretProtector,
    TimeProvider timeProvider) : IAlertChannelService
{
    public async Task<IReadOnlyList<AlertChannelSummaryDto>> ListAsync(CancellationToken cancellationToken)
    {
        var channels = await dbContext.AlertChannels
            .AsNoTracking()
            .Include(c => c.MonitorEndpoints)
            .OrderBy(c => c.Name)
            .ToListAsync(cancellationToken);

        return channels.Select(MapSummary).ToList();
    }

    public async Task<OperationResult<AlertChannelSummaryDto>> CreateAsync(
        UpsertAlertChannelRequest request,
        CancellationToken cancellationToken)
    {
        var (validationError, encryptedConfig) = ValidateAndEncryptConfig(request, existingEncryptedConfig: null);
        if (validationError is not null || encryptedConfig is null)
        {
            return new OperationResult<AlertChannelSummaryDto>(OperationStatus.ValidationError, ErrorMessage: validationError);
        }

        var now = timeProvider.GetUtcNow();
        var entity = new AlertChannel
        {
            Id = Guid.CreateVersion7(),
            Name = request.Name.Trim(),
            Type = request.Type,
            EncryptedConfig = encryptedConfig,
            IsEnabled = request.IsEnabled,
            CreatedAt = now,
            UpdatedAt = now,
        };

        dbContext.AlertChannels.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new OperationResult<AlertChannelSummaryDto>(OperationStatus.Success, MapSummary(entity));
    }

    public async Task<OperationResult<AlertChannelSummaryDto>> UpdateAsync(
        Guid id,
        UpsertAlertChannelRequest request,
        CancellationToken cancellationToken)
    {
        var entity = await dbContext.AlertChannels
            .Include(c => c.MonitorEndpoints)
            .SingleOrDefaultAsync(c => c.Id == id, cancellationToken);

        if (entity is null)
        {
            return new OperationResult<AlertChannelSummaryDto>(OperationStatus.NotFound, ErrorMessage: "Alert channel not found.");
        }

        var (validationError, encryptedConfig) = ValidateAndEncryptConfig(request, entity.EncryptedConfig);
        if (validationError is not null || encryptedConfig is null)
        {
            return new OperationResult<AlertChannelSummaryDto>(OperationStatus.ValidationError, ErrorMessage: validationError);
        }

        entity.Name = request.Name.Trim();
        entity.Type = request.Type;
        entity.EncryptedConfig = encryptedConfig;
        entity.IsEnabled = request.IsEnabled;
        entity.UpdatedAt = timeProvider.GetUtcNow();

        await dbContext.SaveChangesAsync(cancellationToken);
        return new OperationResult<AlertChannelSummaryDto>(OperationStatus.Success, MapSummary(entity));
    }

    public async Task<OperationResult<bool>> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var entity = await dbContext.AlertChannels.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (entity is null)
        {
            return new OperationResult<bool>(OperationStatus.NotFound, ErrorMessage: "Alert channel not found.");
        }

        dbContext.AlertChannels.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return new OperationResult<bool>(OperationStatus.Success, true);
    }

    public async Task<OperationResult<long>> EnqueueTestAlertAsync(Guid channelId, CancellationToken cancellationToken)
    {
        var exists = await dbContext.AlertChannels
            .AsNoTracking()
            .AnyAsync(c => c.Id == channelId, cancellationToken);

        if (!exists)
        {
            return new OperationResult<long>(OperationStatus.NotFound, ErrorMessage: "Alert channel not found.");
        }

        var now = timeProvider.GetUtcNow();
        var notification = new Notification
        {
            MonitorEndpointId = null,
            IncidentId = null,
            AlertChannelId = channelId,
            Type = NotificationType.Test,
            Status = NotificationStatus.Pending,
            Attempts = 0,
            NextRetryAt = now,
            PayloadJson = "{\"message\":\"PingBoard test alert\"}",
            CreatedAt = now,
            UpdatedAt = now,
        };

        dbContext.Notifications.Add(notification);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new OperationResult<long>(OperationStatus.Success, notification.Id);
    }

    public async Task<OperationResult<bool>> SetEndpointChannelsAsync(
        Guid monitorEndpointId,
        IReadOnlyList<Guid> channelIds,
        CancellationToken cancellationToken)
    {
        var endpoint = await dbContext.MonitorEndpoints
            .Include(e => e.Channels)
            .SingleOrDefaultAsync(e => e.Id == monitorEndpointId && !e.IsDeleted, cancellationToken);

        if (endpoint is null)
        {
            return new OperationResult<bool>(OperationStatus.NotFound, ErrorMessage: "Endpoint not found.");
        }

        var validChannelIds = await dbContext.AlertChannels
            .AsNoTracking()
            .Where(c => channelIds.Contains(c.Id))
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);

        endpoint.Channels.Clear();
        foreach (var channelId in validChannelIds.Distinct())
        {
            endpoint.Channels.Add(new MonitorEndpointChannel
            {
                MonitorEndpointId = monitorEndpointId,
                AlertChannelId = channelId,
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return new OperationResult<bool>(OperationStatus.Success, true);
    }

    private (string? Error, string? EncryptedConfig) ValidateAndEncryptConfig(
        UpsertAlertChannelRequest request,
        string? existingEncryptedConfig)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 200)
        {
            return ("Channel name is required and must be 200 characters or fewer.", null);
        }

        return request.Type switch
        {
            AlertChannelType.Telegram => EncryptTelegramConfig(request, existingEncryptedConfig),
            AlertChannelType.Discord => EncryptDiscordConfig(request, existingEncryptedConfig),
            _ => ("Unsupported alert channel type.", null),
        };
    }

    private (string? Error, string? EncryptedConfig) EncryptTelegramConfig(
        UpsertAlertChannelRequest request,
        string? existingEncryptedConfig)
    {
        var token = request.TelegramBotToken?.Trim();
        var chatId = request.TelegramChatId?.Trim();

        if (string.IsNullOrWhiteSpace(token) && string.IsNullOrWhiteSpace(chatId) && existingEncryptedConfig is not null)
        {
            return (null, existingEncryptedConfig);
        }

        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId))
        {
            return ("Telegram BotToken and ChatId are required.", null);
        }

        var json = JsonSerializer.Serialize(new TelegramChannelConfig(token, chatId));
        return (null, secretProtector.Protect(json));
    }

    private (string? Error, string? EncryptedConfig) EncryptDiscordConfig(
        UpsertAlertChannelRequest request,
        string? existingEncryptedConfig)
    {
        var webhookUrl = request.DiscordWebhookUrl?.Trim();
        if (string.IsNullOrWhiteSpace(webhookUrl) && existingEncryptedConfig is not null)
        {
            return (null, existingEncryptedConfig);
        }

        if (string.IsNullOrWhiteSpace(webhookUrl)
            || !Uri.TryCreate(webhookUrl, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return ("Discord WebhookUrl must be a valid https:// URL.", null);
        }

        var json = JsonSerializer.Serialize(new DiscordChannelConfig(webhookUrl));
        return (null, secretProtector.Protect(json));
    }

    private AlertChannelSummaryDto MapSummary(AlertChannel channel) => new(
        channel.Id,
        channel.Name,
        channel.Type,
        MaskConfig(channel),
        channel.IsEnabled,
        channel.MonitorEndpoints.Count,
        channel.CreatedAt);

    private string MaskConfig(AlertChannel channel)
    {
        try
        {
            var json = secretProtector.Unprotect(channel.EncryptedConfig);
            if (channel.Type == AlertChannelType.Telegram)
            {
                var cfg = JsonSerializer.Deserialize<TelegramChannelConfig>(json);
                return cfg is null ? "***" : $"chat:{cfg.ChatId}";
            }

            if (channel.Type == AlertChannelType.Discord)
            {
                var cfg = JsonSerializer.Deserialize<DiscordChannelConfig>(json);
                return cfg is null ? "***" : "https://discord.com/api/webhooks/***";
            }
        }
        catch (Exception)
        {
            // Never leak decryption failure details in summary DTO
        }

        return "***";
    }
}
