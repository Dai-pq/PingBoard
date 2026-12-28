using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Monitoring;

namespace PingBoard.Infrastructure.Alerting;

public sealed record TelegramChannelConfig(
    string BotToken,
    string ChatId,
    string? ApiBaseUrl = null);

public sealed class TelegramAlertSender(
    IHttpClientFactory httpClientFactory,
    ISecretProtector secretProtector) : IAlertSender
{
    public const string ClientName = "AlertWebhook";
    private const string DefaultApiBaseUrl = "https://api.telegram.org";

    public AlertChannelType ChannelType => AlertChannelType.Telegram;

    public async Task<AlertSendResult> SendAsync(
        AlertChannel channel,
        Notification notification,
        CancellationToken cancellationToken)
    {
        TelegramChannelConfig? config;
        try
        {
            var json = secretProtector.Unprotect(channel.EncryptedConfig);
            config = JsonSerializer.Deserialize<TelegramChannelConfig>(json);
        }
        catch (Exception ex)
        {
            return new AlertSendResult(false, $"Failed to decrypt Telegram config: {ex.Message}");
        }

        if (config is null || string.IsNullOrWhiteSpace(config.BotToken) || string.IsNullOrWhiteSpace(config.ChatId))
        {
            return new AlertSendResult(false, "Invalid Telegram channel configuration.");
        }

        var baseUrl = string.IsNullOrWhiteSpace(config.ApiBaseUrl)
            ? DefaultApiBaseUrl
            : config.ApiBaseUrl.TrimEnd('/');
        var requestUri = new Uri($"{baseUrl}/bot{config.BotToken}/sendMessage");
        var text = FormatMessage(notification);

        var client = httpClientFactory.CreateClient(ClientName);
        try
        {
            using var response = await client.PostAsJsonAsync(
                requestUri,
                new
                {
                    chat_id = config.ChatId,
                    text,
                    parse_mode = "HTML",
                    disable_web_page_preview = true,
                },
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
            return new AlertSendResult(false, $"Telegram request error: {ex.Message}");
        }
    }

    internal static string FormatMessage(Notification notification)
    {
        if (notification.Type == NotificationType.Test)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"✅ <b>PingBoard Test Alert</b>\nAlert channel is configured and working.\nTime (UTC): {notification.CreatedAt:yyyy-MM-dd HH:mm:ss}Z");
        }

        IncidentAlertPayload? payload = null;
        try
        {
            payload = JsonSerializer.Deserialize<IncidentAlertPayload>(notification.PayloadJson);
        }
        catch (JsonException)
        {
            // Fallback to raw payload formatting below
        }

        if (payload is null)
        {
            return $"🔔 <b>PingBoard [{notification.Type}]</b>\n{WebUtility.HtmlEncode(notification.PayloadJson)}";
        }

        var name = WebUtility.HtmlEncode(payload.MonitorName);
        var url = WebUtility.HtmlEncode(payload.MonitorUrl);
        var cause = WebUtility.HtmlEncode(payload.Cause ?? payload.ErrorType.ToString());
        var header = notification.Type switch
        {
            NotificationType.Down => $"🔴 <b>DOWN: {name}</b>",
            NotificationType.Up => $"🟢 <b>UP: {name}</b>",
            NotificationType.Degraded => $"🟡 <b>DEGRADED: {name}</b>",
            NotificationType.Recovered => $"🟢 <b>RECOVERED: {name}</b>",
            NotificationType.SslExpiring => $"🟠 <b>SSL EXPIRING: {name}</b>",
            NotificationType.SslInvalid => $"🔴 <b>SSL INVALID: {name}</b>",
            _ => $"🔔 <b>{notification.Type}: {name}</b>",
        };

        var durationLine = payload.DurationSeconds.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $"\nDuration: {payload.DurationSeconds.Value}s")
            : string.Empty;

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{header}\nURL: {url}\nReason: {cause}\nLatency: {payload.LatencyMs} ms{durationLine}\nTime (UTC): {payload.OccurredAtUtc:yyyy-MM-dd HH:mm:ss}Z");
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
            ErrorMessage: string.Create(CultureInfo.InvariantCulture, $"Telegram HTTP {statusCode}: {snippet}"),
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
            if (doc.RootElement.TryGetProperty("parameters", out var parameters)
                && parameters.TryGetProperty("retry_after", out var retryAfterElem)
                && retryAfterElem.TryGetInt32(out var seconds)
                && seconds > 0)
            {
                return TimeSpan.FromSeconds(seconds);
            }
        }
        catch (JsonException)
        {
            // Ignore malformed response body
        }

        return null;
    }
}
