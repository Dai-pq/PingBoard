using System.Globalization;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;

namespace PingBoard.Infrastructure.Monitoring;

public sealed record SslProbeResult(
    bool Connected,
    DateTimeOffset? ExpiresAtUtc,
    bool IsValid,
    SslPolicyErrors PolicyErrors,
    string? ErrorMessage);

public sealed record SslEvaluationResult(
    IReadOnlyList<IncidentAlertPayload> Alerts);

/// <summary>
/// Pure SSL certificate expiration & validity evaluator supporting milestones (30, 14, 7, 1, 0 days),
/// invalid certificate detection, and anti-duplicate suppression.
/// </summary>
public static class SslCertificateEvaluator
{
    private static readonly int[] ExpiryMilestones = [0, 1, 7, 14, 30];

    public static SslEvaluationResult Evaluate(
        MonitorEndpoint endpoint,
        MonitorRuntime runtime,
        SslProbeResult probe,
        DateTimeOffset nowUtc)
    {
        if (!probe.Connected)
        {
            return new SslEvaluationResult([]);
        }

        var alerts = new List<IncidentAlertPayload>();
        var previousValid = runtime.SslIsValid;

        runtime.SslExpiresAt = probe.ExpiresAtUtc;
        runtime.SslIsValid = endpoint.IgnoreTlsErrors ? true : probe.IsValid;
        runtime.UpdatedAt = nowUtc;

        if (!endpoint.IgnoreTlsErrors && !probe.IsValid && previousValid != false)
        {
            alerts.Add(new IncidentAlertPayload(
                endpoint.Id,
                endpoint.Name,
                endpoint.Url,
                NotificationType.SslInvalid,
                IncidentId: null,
                ErrorType.Tls,
                StatusCode: null,
                LatencyMs: 0,
                Cause: probe.ErrorMessage ?? $"SSL certificate invalid ({probe.PolicyErrors}).",
                OccurredAtUtc: nowUtc,
                DurationSeconds: null));
        }

        if (probe.ExpiresAtUtc is { } expiresAt)
        {
            EvaluateExpiryMilestone(endpoint, runtime, expiresAt, nowUtc, alerts);
        }

        return new SslEvaluationResult(alerts);
    }

    private static void EvaluateExpiryMilestone(
        MonitorEndpoint endpoint,
        MonitorRuntime runtime,
        DateTimeOffset expiresAtUtc,
        DateTimeOffset nowUtc,
        List<IncidentAlertPayload> alerts)
    {
        var daysRemaining = (int)Math.Floor((expiresAtUtc - nowUtc).TotalDays);
        if (daysRemaining > 30)
        {
            runtime.LastSslAlertDays = null;
            return;
        }

        var clampedDays = Math.Max(0, daysRemaining);
        var milestone = 30;
        foreach (var candidate in ExpiryMilestones)
        {
            if (candidate >= clampedDays)
            {
                milestone = candidate;
                break;
            }
        }

        if (runtime.LastSslAlertDays.HasValue && milestone >= runtime.LastSslAlertDays.Value)
        {
            return;
        }

        runtime.LastSslAlertDays = milestone;
        var cause = daysRemaining <= 0
            ? string.Create(CultureInfo.InvariantCulture, $"SSL certificate expired on {expiresAtUtc:yyyy-MM-dd HH:mm} UTC.")
            : string.Create(CultureInfo.InvariantCulture, $"SSL certificate expires in {daysRemaining} day(s) ({expiresAtUtc:yyyy-MM-dd HH:mm} UTC).");

        alerts.Add(new IncidentAlertPayload(
            endpoint.Id,
            endpoint.Name,
            endpoint.Url,
            NotificationType.SslExpiring,
            IncidentId: null,
            ErrorType.Tls,
            StatusCode: null,
            LatencyMs: 0,
            Cause: cause,
            OccurredAtUtc: nowUtc,
            DurationSeconds: null));
    }
}

/// <summary>
/// Probes remote HTTPS certificates directly over TCP + <see cref="SslStream"/> routed through
/// <see cref="SsrfSafeConnectCallback"/> (strictly decoupled from the HTTP check connection pool).
/// </summary>
public sealed class SslCertificateProbe(
    SsrfSafeConnectCallback connectCallback,
    TimeProvider timeProvider)
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10);

    public async Task<SslProbeResult> ProbeAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return new SslProbeResult(false, null, false, SslPolicyErrors.None, "Not an HTTPS URI.");
        }

        using var timeoutCts = new CancellationTokenSource(ProbeTimeout, timeProvider);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            var port = uri.IsDefaultPort ? 443 : uri.Port;
            await using var networkStream = await connectCallback.ConnectTcpAsync(uri.Host, port, linkedCts.Token);

            var capturedErrors = SslPolicyErrors.None;
            DateTimeOffset? expiresAtUtc = null;

            await using var sslStream = new SslStream(
                networkStream,
                leaveInnerStreamOpen: false,
#pragma warning disable CA5359 // Inspection-only TLS handshake captures cert metadata & exact SslPolicyErrors; no application data is sent
                userCertificateValidationCallback: (_, certificate, _, sslPolicyErrors) =>
                {
                    capturedErrors = sslPolicyErrors;
                    if (certificate is not null)
                    {
                        using var x509 = new X509Certificate2(certificate);
                        expiresAtUtc = new DateTimeOffset(x509.NotAfter.ToUniversalTime(), TimeSpan.Zero);
                    }

                    return true;
                });
#pragma warning restore CA5359

            await sslStream.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions { TargetHost = uri.Host },
                linkedCts.Token);

            var isValid = capturedErrors == SslPolicyErrors.None && expiresAtUtc.HasValue;
            var errorMessage = isValid ? null : $"SSL certificate validation failed: {capturedErrors}.";
            return new SslProbeResult(true, expiresAtUtc, isValid, capturedErrors, errorMessage);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new SslProbeResult(false, null, false, SslPolicyErrors.None, ex.Message);
        }
    }
}
