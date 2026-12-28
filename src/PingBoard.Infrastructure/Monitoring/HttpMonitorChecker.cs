using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Domain.Services;

namespace PingBoard.Infrastructure.Monitoring;

/// <summary>
/// Performs HTTP/HTTPS endpoint checks with socket-level SSRF protection,
/// manual redirect validation (up to 5 hops), per-check timeout, encrypted custom headers,
/// and strict response-header-only reading to keep memory bounded.
/// </summary>
public sealed class HttpMonitorChecker(
    IHttpClientFactory httpClientFactory,
    ISecretProtector secretProtector,
    TimeProvider timeProvider,
    IOptions<SsrfOptions> ssrfOptions,
    ILogger<HttpMonitorChecker> logger) : IMonitorChecker
{
    public const string StrictClientName = "MonitorStrict";
    public const string InsecureTlsClientName = "MonitorInsecureTls";

    private const int MaxErrorMessageLength = 500;

    private static readonly string UserAgentValue = BuildUserAgent();

    private static readonly HashSet<string> SensitiveRedirectHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization",
        "Cookie",
        "Proxy-Authorization",
    };

    public MonitorType SupportedType => MonitorType.Http;

    public async Task<CheckOutcome> CheckAsync(
        MonitorEndpoint endpoint,
        DateTimeOffset scheduledAtUtc,
        CancellationToken cancellationToken)
    {
        var checkedAtUtc = timeProvider.GetUtcNow();
        var startTimestamp = timeProvider.GetTimestamp();

        if (!Uri.TryCreate(endpoint.Url, UriKind.Absolute, out var initialUri)
            || !SsrfIpValidator.IsAllowedScheme(initialUri.Scheme))
        {
            return Failure(
                endpoint.Id,
                scheduledAtUtc,
                checkedAtUtc,
                ElapsedMs(startTimestamp),
                ErrorType.SsrfBlocked,
                "Only http:// and https:// URLs are permitted.");
        }

        if (!TryDecryptHeaders(endpoint, out var customHeaders))
        {
            return Failure(
                endpoint.Id,
                scheduledAtUtc,
                checkedAtUtc,
                ElapsedMs(startTimestamp),
                ErrorType.Unknown,
                "Failed to decrypt custom request headers.");
        }

        var timeoutSeconds = Math.Clamp(endpoint.TimeoutSeconds, 1, 30);
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds), timeProvider);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            return await ExecuteWithRedirectsAsync(
                endpoint,
                initialUri,
                customHeaders,
                scheduledAtUtc,
                checkedAtUtc,
                startTimestamp,
                linkedCts.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var (errorType, message) = ClassifyException(ex, timeoutCts.IsCancellationRequested);
            return Failure(
                endpoint.Id,
                scheduledAtUtc,
                checkedAtUtc,
                ElapsedMs(startTimestamp),
                errorType,
                Truncate(message));
        }
    }

    private async Task<CheckOutcome> ExecuteWithRedirectsAsync(
        MonitorEndpoint endpoint,
        Uri initialUri,
        Dictionary<string, string>? customHeaders,
        DateTimeOffset scheduledAtUtc,
        DateTimeOffset checkedAtUtc,
        long startTimestamp,
        CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient(endpoint.IgnoreTlsErrors ? InsecureTlsClientName : StrictClientName);
        var currentUri = initialUri;
        var currentMethod = ParseMethod(endpoint.Method);
        var includeBody = !string.IsNullOrEmpty(endpoint.RequestBody)
            && currentMethod != HttpMethod.Get
            && currentMethod != HttpMethod.Head;
        var initialOrigin = GetOrigin(initialUri);
        var maxRedirects = Math.Max(0, ssrfOptions.Value.MaxRedirects);
        var redirectCount = 0;

        while (true)
        {
            var sameOrigin = string.Equals(GetOrigin(currentUri), initialOrigin, StringComparison.OrdinalIgnoreCase);
            using var request = BuildRequest(
                currentMethod,
                currentUri,
                customHeaders,
                includeBody ? endpoint.RequestBody : null,
                sameOrigin);

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!endpoint.FollowRedirects
                || !IsRedirectStatusCode(response.StatusCode)
                || response.Headers.Location is not { } location)
            {
                return EvaluateResponse(endpoint, response.StatusCode, scheduledAtUtc, checkedAtUtc, startTimestamp);
            }

            if (redirectCount >= maxRedirects)
            {
                return RedirectLimitExceeded(endpoint.Id, (int)response.StatusCode, maxRedirects, scheduledAtUtc, checkedAtUtc, startTimestamp);
            }

            var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
            if (!SsrfIpValidator.IsAllowedScheme(nextUri.Scheme))
            {
                return Failure(
                    endpoint.Id,
                    scheduledAtUtc,
                    checkedAtUtc,
                    ElapsedMs(startTimestamp),
                    ErrorType.SsrfBlocked,
                    $"Redirect to unsupported scheme '{nextUri.Scheme}' blocked.");
            }

            if (ShouldSwitchToGet(response.StatusCode, currentMethod))
            {
                currentMethod = HttpMethod.Get;
                includeBody = false;
            }

            currentUri = nextUri;
            redirectCount++;
        }
    }

    private CheckOutcome EvaluateResponse(
        MonitorEndpoint endpoint,
        HttpStatusCode httpStatusCode,
        DateTimeOffset scheduledAtUtc,
        DateTimeOffset checkedAtUtc,
        long startTimestamp)
    {
        var statusCode = (int)httpStatusCode;
        var latencyMs = ElapsedMs(startTimestamp);
        if (ExpectedStatusCodeParser.IsMatch(endpoint.ExpectedStatusCodes, statusCode))
        {
            return new CheckOutcome(
                endpoint.Id,
                scheduledAtUtc,
                checkedAtUtc,
                IsSuccess: true,
                StatusCode: statusCode,
                LatencyMs: latencyMs,
                ErrorType: ErrorType.None,
                ErrorMessage: null);
        }

        return new CheckOutcome(
            endpoint.Id,
            scheduledAtUtc,
            checkedAtUtc,
            IsSuccess: false,
            StatusCode: statusCode,
            LatencyMs: latencyMs,
            ErrorType: ErrorType.StatusMismatch,
            ErrorMessage: Truncate(string.Create(
                CultureInfo.InvariantCulture,
                $"Unexpected HTTP status {statusCode} (expected {endpoint.ExpectedStatusCodes}).")));
    }

    private CheckOutcome RedirectLimitExceeded(
        Guid endpointId,
        int statusCode,
        int maxRedirects,
        DateTimeOffset scheduledAtUtc,
        DateTimeOffset checkedAtUtc,
        long startTimestamp)
        => new(
            endpointId,
            scheduledAtUtc,
            checkedAtUtc,
            IsSuccess: false,
            StatusCode: statusCode,
            LatencyMs: ElapsedMs(startTimestamp),
            ErrorType: ErrorType.Unknown,
            ErrorMessage: string.Create(
                CultureInfo.InvariantCulture,
                $"Maximum redirect limit ({maxRedirects}) exceeded."));

    private bool TryDecryptHeaders(MonitorEndpoint endpoint, out Dictionary<string, string>? headers)
    {
        try
        {
            headers = DecryptHeaders(endpoint.EncryptedHeaders);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to decrypt custom headers for monitor {MonitorId}", endpoint.Id);
            headers = null;
            return false;
        }
    }

    internal static async Task<byte[]> ReadBodyCappedAsync(
        HttpContent content,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream(Math.Min(maxBytes, 4096));
        var chunk = new byte[Math.Min(maxBytes, 4096)];
        var remaining = maxBytes;

        while (remaining > 0)
        {
            var toRead = Math.Min(chunk.Length, remaining);
            var bytesRead = await stream.ReadAsync(chunk.AsMemory(0, toRead), cancellationToken);
            if (bytesRead == 0)
            {
                break;
            }

            buffer.Write(chunk, 0, bytesRead);
            remaining -= bytesRead;
        }

        return buffer.ToArray();
    }

    internal static (ErrorType ErrorType, string Message) ClassifyException(Exception ex, bool isTimeout)
    {
        if (FindInChain<SsrfBlockedException>(ex) is { } ssrfEx)
        {
            return (ErrorType.SsrfBlocked, ssrfEx.Message);
        }

        if (isTimeout || ex is OperationCanceledException or TimeoutException)
        {
            return (ErrorType.Timeout, "Request timed out.");
        }

        if (FindInChain<AuthenticationException>(ex) is { } authEx)
        {
            return (ErrorType.Tls, $"TLS error: {authEx.Message}");
        }

        if (ex is HttpRequestException httpEx)
        {
            if (httpEx.HttpRequestError == HttpRequestError.NameResolutionError)
            {
                return (ErrorType.Dns, $"DNS resolution failed: {httpEx.Message}");
            }

            if (httpEx.HttpRequestError == HttpRequestError.SecureConnectionError)
            {
                return (ErrorType.Tls, $"TLS handshake failed: {httpEx.Message}");
            }
        }

        if (FindInChain<SocketException>(ex) is { } socketEx)
        {
            return socketEx.SocketErrorCode switch
            {
                SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData =>
                    (ErrorType.Dns, $"DNS lookup failed ({socketEx.SocketErrorCode})."),
                SocketError.TimedOut =>
                    (ErrorType.Timeout, "TCP connection timed out."),
                SocketError.ConnectionRefused or SocketError.HostUnreachable
                    or SocketError.NetworkUnreachable or SocketError.ConnectionReset =>
                    (ErrorType.ConnectionRefused, $"Connection failed ({socketEx.SocketErrorCode})."),
                _ => (ErrorType.ConnectionRefused, $"Socket error ({socketEx.SocketErrorCode}): {socketEx.Message}"),
            };
        }

        if (ex is HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } connEx)
        {
            return (ErrorType.ConnectionRefused, $"Connection error: {connEx.Message}");
        }

        return (ErrorType.Unknown, ex.Message);
    }

    private static T? FindInChain<T>(Exception ex)
        where T : Exception
    {
        for (Exception? current = ex; current is not null; current = current.InnerException)
        {
            if (current is T matched)
            {
                return matched;
            }
        }

        return null;
    }

    private Dictionary<string, string>? DecryptHeaders(string? encryptedHeaders)
    {
        if (string.IsNullOrWhiteSpace(encryptedHeaders))
        {
            return null;
        }

        var json = secretProtector.Unprotect(encryptedHeaders);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(json);
    }

    private static HttpRequestMessage BuildRequest(
        HttpMethod method,
        Uri uri,
        Dictionary<string, string>? customHeaders,
        string? requestBody,
        bool includeSensitiveHeaders)
    {
        var request = new HttpRequestMessage(method, uri);
        try
        {
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgentValue);

            string? explicitContentType = null;
            if (customHeaders is not null)
            {
                foreach (var (key, value) in customHeaders)
                {
                    if (string.IsNullOrWhiteSpace(key))
                    {
                        continue;
                    }

                    if (!includeSensitiveHeaders && SensitiveRedirectHeaders.Contains(key))
                    {
                        continue;
                    }

                    if (string.Equals(key, "Content-Type", StringComparison.OrdinalIgnoreCase))
                    {
                        explicitContentType = value;
                        continue;
                    }

                    request.Headers.TryAddWithoutValidation(key, value);
                }
            }

            if (requestBody is not null)
            {
                var content = new StringContent(requestBody, Encoding.UTF8);
                if (!string.IsNullOrWhiteSpace(explicitContentType)
                    && MediaTypeHeaderValue.TryParse(explicitContentType, out var parsedMediaType))
                {
                    content.Headers.ContentType = parsedMediaType;
                }
                else
                {
                    content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
                    {
                        CharSet = "utf-8",
                    };
                }

                request.Content = content;
            }

            return request;
        }
        catch
        {
            request.Dispose();
            throw;
        }
    }

    private static HttpMethod ParseMethod(string? method)
        => method?.Trim().ToUpperInvariant() switch
        {
            "HEAD" => HttpMethod.Head,
            "POST" => HttpMethod.Post,
            _ => HttpMethod.Get,
        };

    private static bool IsRedirectStatusCode(HttpStatusCode statusCode)
        => statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static bool ShouldSwitchToGet(HttpStatusCode statusCode, HttpMethod currentMethod)
        => statusCode == HttpStatusCode.SeeOther
           || ((statusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found)
               && currentMethod == HttpMethod.Post);

    private static string GetOrigin(Uri uri)
        => string.Create(CultureInfo.InvariantCulture, $"{uri.Scheme}://{uri.Host}:{uri.Port}");

    private int ElapsedMs(long startTimestamp)
    {
        var elapsed = timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds;
        return elapsed <= 0 ? 0 : (int)Math.Round(elapsed, MidpointRounding.AwayFromZero);
    }

    private static CheckOutcome Failure(
        Guid endpointId,
        DateTimeOffset scheduledAtUtc,
        DateTimeOffset checkedAtUtc,
        int latencyMs,
        ErrorType errorType,
        string errorMessage)
        => new(
            endpointId,
            scheduledAtUtc,
            checkedAtUtc,
            IsSuccess: false,
            StatusCode: null,
            LatencyMs: latencyMs,
            ErrorType: errorType,
            ErrorMessage: Truncate(errorMessage));

    private static string Truncate(string message)
        => message.Length <= MaxErrorMessageLength
            ? message
            : message[..MaxErrorMessageLength];

    private static string BuildUserAgent()
    {
        var version = typeof(HttpMonitorChecker).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "1.0.0";
        var plusIndex = version.IndexOf('+', StringComparison.Ordinal);
        if (plusIndex > 0)
        {
            version = version[..plusIndex];
        }

        return $"PingBoard/{version} (+https://github.com/Dai-pq/PingBoard)";
    }
}
