using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Monitoring;
using Xunit;

namespace PingBoard.UnitTests.Monitoring;

public sealed class HttpMonitorCheckerTests
{
    [Fact]
    public async Task CheckAsync_PostWithEncryptedHeadersAndBody_SucceedsAndMatchesStatus()
    {
        var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        var protector = Substitute.For<ISecretProtector>();
        var headersJson = JsonSerializer.Serialize(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["X-Api-Key"] = "secret-key",
            ["Content-Type"] = "application/json",
        });
        protector.Unprotect("v1:enc").Returns(headersJson);

        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;
        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            capturedRequest = req;
            capturedBody = req.Content is null ? null : await req.Content.ReadAsStringAsync(ct);
            fakeTime.Advance(TimeSpan.FromMilliseconds(42));
            return new HttpResponseMessage(HttpStatusCode.Created);
        });

        var (checker, requestedClientNames) = CreateChecker(handler, protector, fakeTime);
        var endpoint = CreateEndpoint(url: "https://api.example.com/health", method: "POST", expectedStatusCodes: "200-204");
        endpoint.EncryptedHeaders = "v1:enc";
        endpoint.RequestBody = "{\"ping\":true}";

        var outcome = await checker.CheckAsync(endpoint, fakeTime.GetUtcNow(), CancellationToken.None);

        outcome.IsSuccess.Should().BeTrue();
        outcome.StatusCode.Should().Be(201);
        outcome.LatencyMs.Should().Be(42);
        outcome.ErrorType.Should().Be(ErrorType.None);
        requestedClientNames.Should().Equal(HttpMonitorChecker.StrictClientName);
        capturedRequest!.Method.Should().Be(HttpMethod.Post);
        capturedRequest.Headers.GetValues("X-Api-Key").Should().Equal("secret-key");
        capturedRequest.Headers.UserAgent.ToString().Should().Contain("PingBoard/");
        capturedBody.Should().Be("{\"ping\":true}");
    }

    [Fact]
    public async Task CheckAsync_IgnoreTlsErrorsTrue_UsesInsecureTlsNamedClient()
    {
        var fakeTime = new FakeTimeProvider();
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var (checker, requestedClientNames) = CreateChecker(handler, Substitute.For<ISecretProtector>(), fakeTime);
        var endpoint = CreateEndpoint(ignoreTlsErrors: true);

        var outcome = await checker.CheckAsync(endpoint, fakeTime.GetUtcNow(), CancellationToken.None);

        outcome.IsSuccess.Should().BeTrue();
        requestedClientNames.Should().Equal(HttpMonitorChecker.InsecureTlsClientName);
    }

    [Fact]
    public async Task CheckAsync_FollowRedirects_ValidatesHopsAndStripsSensitiveHeadersCrossOrigin()
    {
        var fakeTime = new FakeTimeProvider();
        var protector = Substitute.For<ISecretProtector>();
        protector.Unprotect("v1:auth").Returns(JsonSerializer.Serialize(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Authorization"] = "Bearer top-secret",
            ["X-Trace"] = "keep-me",
        }));

        var seenUris = new List<Uri>();
        var hop2HadAuth = false;
        var hop2HadTrace = false;

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            seenUris.Add(req.RequestUri!);
            if (seenUris.Count == 1)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://other.example.org/final");
                return Task.FromResult(redirect);
            }

            hop2HadAuth = req.Headers.Contains("Authorization");
            hop2HadTrace = req.Headers.Contains("X-Trace");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        var (checker, _) = CreateChecker(handler, protector, fakeTime);
        var endpoint = CreateEndpoint(url: "https://start.example.com/old");
        endpoint.EncryptedHeaders = "v1:auth";
        endpoint.FollowRedirects = true;

        var outcome = await checker.CheckAsync(endpoint, fakeTime.GetUtcNow(), CancellationToken.None);

        outcome.IsSuccess.Should().BeTrue();
        outcome.StatusCode.Should().Be(200);
        seenUris.Should().HaveCount(2);
        hop2HadAuth.Should().BeFalse();
        hop2HadTrace.Should().BeTrue();
    }

    [Fact]
    public async Task CheckAsync_RedirectExceedsMaxFiveHops_ReturnsFailure()
    {
        var fakeTime = new FakeTimeProvider();
        var hop = 0;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            hop++;
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri($"https://example.com/hop-{hop}");
            return Task.FromResult(redirect);
        });

        var (checker, _) = CreateChecker(handler, Substitute.For<ISecretProtector>(), fakeTime);
        var endpoint = CreateEndpoint();

        var outcome = await checker.CheckAsync(endpoint, fakeTime.GetUtcNow(), CancellationToken.None);

        outcome.IsSuccess.Should().BeFalse();
        outcome.StatusCode.Should().Be(302);
        outcome.ErrorType.Should().Be(ErrorType.Unknown);
        outcome.ErrorMessage.Should().Contain("Maximum redirect limit (5) exceeded");
    }

    [Fact]
    public async Task CheckAsync_RedirectToDisallowedScheme_ReturnsSsrfBlocked()
    {
        var fakeTime = new FakeTimeProvider();
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("file:///etc/passwd");
            return Task.FromResult(redirect);
        });

        var (checker, _) = CreateChecker(handler, Substitute.For<ISecretProtector>(), fakeTime);
        var endpoint = CreateEndpoint();

        var outcome = await checker.CheckAsync(endpoint, fakeTime.GetUtcNow(), CancellationToken.None);

        outcome.IsSuccess.Should().BeFalse();
        outcome.ErrorType.Should().Be(ErrorType.SsrfBlocked);
    }

    [Fact]
    public async Task CheckAsync_FollowRedirectsFalse_Evaluates302Directly()
    {
        var fakeTime = new FakeTimeProvider();
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("https://example.com/next");
            return Task.FromResult(redirect);
        });

        var (checker, _) = CreateChecker(handler, Substitute.For<ISecretProtector>(), fakeTime);
        var endpoint = CreateEndpoint(expectedStatusCodes: "200-299");
        endpoint.FollowRedirects = false;

        var outcome = await checker.CheckAsync(endpoint, fakeTime.GetUtcNow(), CancellationToken.None);

        outcome.IsSuccess.Should().BeFalse();
        outcome.StatusCode.Should().Be(302);
        outcome.ErrorType.Should().Be(ErrorType.StatusMismatch);
    }

    [Fact]
    public async Task CheckAsync_Timeout_ClassifiesAsTimeout()
    {
        var fakeTime = new FakeTimeProvider();
        var handler = new StubHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var (checker, _) = CreateChecker(handler, Substitute.For<ISecretProtector>(), fakeTime);
        var endpoint = CreateEndpoint();
        endpoint.TimeoutSeconds = 5;

        var checkTask = checker.CheckAsync(endpoint, fakeTime.GetUtcNow(), CancellationToken.None);
        fakeTime.Advance(TimeSpan.FromSeconds(5));
        var outcome = await checkTask;

        outcome.IsSuccess.Should().BeFalse();
        outcome.ErrorType.Should().Be(ErrorType.Timeout);
    }

    [Fact]
    public async Task CheckAsync_SsrfBlockedException_ClassifiesAsSsrfBlocked()
    {
        var fakeTime = new FakeTimeProvider();
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new HttpRequestException("blocked", new SsrfBlockedException("Private IP blocked")));
        var (checker, _) = CreateChecker(handler, Substitute.For<ISecretProtector>(), fakeTime);

        var outcome = await checker.CheckAsync(CreateEndpoint(), fakeTime.GetUtcNow(), CancellationToken.None);

        outcome.IsSuccess.Should().BeFalse();
        outcome.ErrorType.Should().Be(ErrorType.SsrfBlocked);
    }

    [Theory]
    [InlineData(SocketError.HostNotFound, ErrorType.Dns)]
    [InlineData(SocketError.ConnectionRefused, ErrorType.ConnectionRefused)]
    [InlineData(SocketError.TimedOut, ErrorType.Timeout)]
    public void ClassifyException_MapsSocketErrorsAccurately(SocketError socketError, ErrorType expected)
    {
        var ex = new HttpRequestException("socket", new SocketException((int)socketError));

        var (actual, _) = HttpMonitorChecker.ClassifyException(ex, isTimeout: false);

        actual.Should().Be(expected);
    }

    [Fact]
    public void ClassifyException_MapsAuthenticationExceptionToTls()
    {
        var ex = new HttpRequestException("tls", new AuthenticationException("cert expired"));

        var (actual, _) = HttpMonitorChecker.ClassifyException(ex, isTimeout: false);

        actual.Should().Be(ErrorType.Tls);
    }

    [Fact]
    public async Task ReadBodyCappedAsync_CapsLargePayloadsAt64Kb()
    {
        var payload = new byte[128 * 1024];
        Array.Fill(payload, (byte)'A');
        using var content = new ByteArrayContent(payload);

        var read = await HttpMonitorChecker.ReadBodyCappedAsync(content, 64 * 1024, CancellationToken.None);

        read.Length.Should().Be(64 * 1024);
        Encoding.ASCII.GetString(read, 0, 4).Should().Be("AAAA");
    }

    private static (HttpMonitorChecker Checker, List<string> RequestedClients) CreateChecker(
        HttpMessageHandler handler,
        ISecretProtector protector,
        TimeProvider timeProvider)
    {
        var requestedClients = new List<string>();
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(callInfo =>
        {
            requestedClients.Add(callInfo.Arg<string>());
            return new HttpClient(handler, disposeHandler: false)
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
        });

        var checker = new HttpMonitorChecker(
            factory,
            protector,
            timeProvider,
            Options.Create(new SsrfOptions()),
            NullLogger<HttpMonitorChecker>.Instance);

        return (checker, requestedClients);
    }

    private static MonitorEndpoint CreateEndpoint(
        string url = "https://example.com/health",
        string method = "GET",
        string expectedStatusCodes = "200-399",
        bool ignoreTlsErrors = false)
        => new()
        {
            Id = Guid.CreateVersion7(),
            Name = "Test API",
            Url = url,
            Method = method,
            ExpectedStatusCodes = expectedStatusCodes,
            IgnoreTlsErrors = ignoreTlsErrors,
            FollowRedirects = true,
            IntervalSeconds = 60,
            RetryIntervalSeconds = 15,
            TimeoutSeconds = 10,
        };

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(request, cancellationToken);
    }
}
