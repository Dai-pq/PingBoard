using System.Net;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using NSubstitute;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Alerting;
using PingBoard.Infrastructure.Monitoring;
using PingBoard.Infrastructure.Persistence;
using Xunit;

namespace PingBoard.UnitTests.Alerting;

public sealed class DiscordAlertSenderTests
{
    [Fact]
    public async Task SendAsync_ValidWebhook_PostsEmbedPayloadAndSucceeds()
    {
        var protector = Substitute.For<ISecretProtector>();
        protector.Unprotect("v1:discord").Returns(
            JsonSerializer.Serialize(new DiscordChannelConfig("https://discord.com/api/webhooks/123/token")));

        string? capturedBody = null;
        var handler = new StubHandler(async (req, ct) =>
        {
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        });

        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(TelegramAlertSender.ClientName).Returns(new HttpClient(handler, disposeHandler: false));

        var sender = new DiscordAlertSender(factory, protector);
        var channel = new AlertChannel { Id = Guid.CreateVersion7(), Type = AlertChannelType.Discord, EncryptedConfig = "v1:discord" };
        var payload = new IncidentAlertPayload(
            Guid.CreateVersion7(),
            "Orders API",
            "https://api.example.com/orders",
            NotificationType.Degraded,
            Guid.CreateVersion7(),
            ErrorType.None,
            200,
            1450,
            "Latency 1450 ms exceeded threshold 500 ms.",
            new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero),
            null);

        var notification = new Notification
        {
            Type = NotificationType.Degraded,
            PayloadJson = JsonSerializer.Serialize(payload),
            CreatedAt = payload.OccurredAtUtc,
        };

        var result = await sender.SendAsync(channel, notification, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        using var doc = JsonDocument.Parse(capturedBody!);
        var embed = doc.RootElement.GetProperty("embeds")[0];
        embed.GetProperty("title").GetString().Should().Be("[Degraded] Orders API");
        embed.GetProperty("description").GetString().Should().Contain("1450 ms");
    }

    [Fact]
    public async Task SendAsync_Http429_ParsesDiscordRetryAfterBody()
    {
        var protector = Substitute.For<ISecretProtector>();
        protector.Unprotect("v1:discord").Returns(
            JsonSerializer.Serialize(new DiscordChannelConfig("https://discord.com/api/webhooks/123/token")));

        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("{\"retry_after\":12.4}", Encoding.UTF8, "application/json"),
        }));

        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(TelegramAlertSender.ClientName).Returns(new HttpClient(handler, disposeHandler: false));

        var sender = new DiscordAlertSender(factory, protector);
        var channel = new AlertChannel { Id = Guid.CreateVersion7(), Type = AlertChannelType.Discord, EncryptedConfig = "v1:discord" };
        var notification = new Notification { Type = NotificationType.Test, PayloadJson = "{}", CreatedAt = DateTimeOffset.UtcNow };

        var result = await sender.SendAsync(channel, notification, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.RetryAfter.Should().Be(TimeSpan.FromSeconds(13));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => fn(request, cancellationToken);
    }
}
