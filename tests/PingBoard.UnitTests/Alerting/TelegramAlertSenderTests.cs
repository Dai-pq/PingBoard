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
using Xunit;

namespace PingBoard.UnitTests.Alerting;

public sealed class TelegramAlertSenderTests
{
    [Fact]
    public async Task SendAsync_ValidTelegramResponse_PostsFormattedHtmlAndSucceeds()
    {
        var protector = Substitute.For<ISecretProtector>();
        protector.Unprotect("v1:cfg").Returns(JsonSerializer.Serialize(new TelegramChannelConfig("123:SECRET", "-100999")));

        Uri? capturedUri = null;
        string? capturedBody = null;
        var handler = new StubHandler(async (req, ct) =>
        {
            capturedUri = req.RequestUri;
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json"),
            };
        });

        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(TelegramAlertSender.ClientName).Returns(new HttpClient(handler, disposeHandler: false));

        var sender = new TelegramAlertSender(factory, protector);
        var channel = new AlertChannel { Id = Guid.CreateVersion7(), Type = AlertChannelType.Telegram, EncryptedConfig = "v1:cfg" };
        var payload = new IncidentAlertPayload(
            Guid.CreateVersion7(),
            "Payments <Prod>",
            "https://api.example.com/pay",
            NotificationType.Down,
            Guid.CreateVersion7(),
            ErrorType.Timeout,
            null,
            10000,
            "Request timed out.",
            new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero),
            null);

        var notification = new Notification
        {
            Type = NotificationType.Down,
            PayloadJson = JsonSerializer.Serialize(payload),
            CreatedAt = payload.OccurredAtUtc,
        };

        var result = await sender.SendAsync(channel, notification, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        capturedUri!.AbsoluteUri.Should().Be("https://api.telegram.org/bot123:SECRET/sendMessage");
        using var doc = JsonDocument.Parse(capturedBody!);
        doc.RootElement.GetProperty("chat_id").GetString().Should().Be("-100999");
        doc.RootElement.GetProperty("text").GetString().Should().Contain("Payments &lt;Prod&gt;");
    }

    [Fact]
    public async Task SendAsync_Http429_ParsesTelegramRetryAfterParameter()
    {
        var protector = Substitute.For<ISecretProtector>();
        protector.Unprotect("v1:cfg").Returns(JsonSerializer.Serialize(new TelegramChannelConfig("123:SECRET", "-100999")));

        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("{\"ok\":false,\"parameters\":{\"retry_after\":42}}", Encoding.UTF8, "application/json"),
        }));

        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(TelegramAlertSender.ClientName).Returns(new HttpClient(handler, disposeHandler: false));

        var sender = new TelegramAlertSender(factory, protector);
        var channel = new AlertChannel { Id = Guid.CreateVersion7(), Type = AlertChannelType.Telegram, EncryptedConfig = "v1:cfg" };
        var notification = new Notification { Type = NotificationType.Test, PayloadJson = "{}", CreatedAt = DateTimeOffset.UtcNow };

        var result = await sender.SendAsync(channel, notification, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.RetryAfter.Should().Be(TimeSpan.FromSeconds(42));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => fn(request, cancellationToken);
    }
}
