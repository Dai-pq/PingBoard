using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Monitoring;
using PingBoard.Infrastructure.Persistence;

namespace PingBoard.Infrastructure.Alerting;

public sealed class DiscordAlertSender(
    IHttpClientFactory httpClientFactory,
    ISecretProtector secretProtector) : IAlertSender
{
    public AlertChannelType ChannelType => AlertChannelType.Discord;

    public async Task<AlertSendResult> SendAsync(
        AlertChannel channel,
        Notification notification,
        CancellationToken cancellationToken)
    {
        DiscordChannelConfig? config;
        try
        {
            var json = secretProtector.Unprotect(channel.EncryptedConfig);
            config = JsonSerializer.Deserialize<DiscordChannelConfig>(json);
        }
        catch (Exception ex)
        {
            return new AlertSendResult(false, $"Failed to decrypt Discord config: {ex.Message}");
        }

        if (config is null || !Uri.TryCreate(config.WebhookUrl, UriKind.Absolute, out var webhookUri))
        {
            return new AlertSendResult(false, "Invalid Discord webhook URL.");
        }

        var embed = BuildEmbed(notification);
        var client = httpClientFactory.CreateClient(TelegramAlertSender.ClientName);

        try
        {
            using var response = await client.PostAsJsonAsync(
                webhookUri,
                new { embeds = new[] { embed } },
                cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                return new AlertSendResult(true);
            }

            return await BuildFailureResultAsync(response, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new AlertSendResult(false, $"Discord request error: {ex.Message}");
        }
    }

    internal static object BuildEmbed(Notification notification)
    {
        if (notification.Type == NotificationType.Test)
        {
            return new
            {
                title = "✅ PingBoard Test Alert",
                description = "Discord alert channel is configured and working.",
                color = 0x2E7D32,
                timestamp = notification.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
            };
        }

        IncidentAlertPayload? payload = null;
        try
        {
            payload = JsonSerializer.Deserialize<IncidentAlertPayload>(notification.PayloadJson);
        }
        catch (JsonException)
        {
            // Fallback below
        }

        var color = notification.Type switch
        {
            NotificationType.Down or NotificationType.SslInvalid => 0xC62828,
            NotificationType.Degraded or NotificationType.SslExpiring => 0xEF6C00,
            NotificationType.Up or NotificationType.Recovered => 0x2E7D32,
            _ => 0x1565C0,
        };

        if (payload is null)
        {
            return new
            {
                title = $"PingBoard [{notification.Type}]",
                description = notification.PayloadJson,
                color,
                timestamp = notification.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
            };
        }

        var durationLine = payload.DurationSeconds.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $"\n**Duration:** {payload.DurationSeconds.Value}s")
            : string.Empty;

        return new
        {
            title = $"[{notification.Type}] {payload.MonitorName}",
            description = string.Create(
                CultureInfo.InvariantCulture,
                $"**URL:** {payload.MonitorUrl}\n**Reason:** {payload.Cause ?? payload.ErrorType.ToString()}\n**Latency:** {payload.LatencyMs} ms{durationLine}"),
            color,
            timestamp = payload.OccurredAtUtc.ToString("O", CultureInfo.InvariantCulture),
        };
    }

    private static async Task<AlertSendResult> BuildFailureResultAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var statusCode = (int)response.StatusCode;
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        TimeSpan? retryAfter = null;
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            retryAfter = ExtractRetryAfter(response, body);
        }

        var snippet = body.Length <= 300 ? body : body[..300];
        return new AlertSendResult(
            IsSuccess: false,
            ErrorMessage: string.Create(CultureInfo.InvariantCulture, $"Discord HTTP {statusCode}: {snippet}"),
            RetryAfter: retryAfter);
    }

    private static TimeSpan? ExtractRetryAfter(HttpResponseMessage response, string body)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta && delta > TimeSpan.Zero)
        {
            return delta;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("retry_after", out var retryElem)
                && retryElem.TryGetDouble(out var seconds)
                && seconds > 0)
            {
                return TimeSpan.FromSeconds(Math.Ceiling(seconds));
            }
        }
        catch (JsonException)
        {
            // Ignore malformed response body
        }

        return null;
    }
}
