using System.Net.Security;
using AwesomeAssertions;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Monitoring;
using Xunit;

namespace PingBoard.UnitTests.Monitoring;

public sealed class SslCertificateEvaluatorTests
{
    [Fact]
    public void Evaluate_TriggersMilestones30_14_7_1_0_WithoutDuplicates_AndResetsOnRenewal()
    {
        var now = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var endpoint = CreateHttpsEndpoint();
        var runtime = new MonitorRuntime { MonitorEndpointId = endpoint.Id };

        // 60 days remaining -> no alert
        var res60 = SslCertificateEvaluator.Evaluate(endpoint, runtime, ValidProbe(now.AddDays(60)), now);
        res60.Alerts.Should().BeEmpty();
        runtime.LastSslAlertDays.Should().BeNull();

        // 29 days remaining -> triggers 30-day milestone
        var res29 = SslCertificateEvaluator.Evaluate(endpoint, runtime, ValidProbe(now.AddDays(29)), now);
        res29.Alerts.Should().ContainSingle(a => a.NotificationType == NotificationType.SslExpiring);
        runtime.LastSslAlertDays.Should().Be(30);

        // 20 days remaining -> still in 30-day milestone bucket, NO duplicate alert
        var res20 = SslCertificateEvaluator.Evaluate(endpoint, runtime, ValidProbe(now.AddDays(20)), now);
        res20.Alerts.Should().BeEmpty();

        // 14 days -> triggers 14-day milestone
        var res14 = SslCertificateEvaluator.Evaluate(endpoint, runtime, ValidProbe(now.AddDays(14)), now);
        res14.Alerts.Should().ContainSingle(a => a.NotificationType == NotificationType.SslExpiring);
        runtime.LastSslAlertDays.Should().Be(14);

        // 7 days -> triggers 7-day milestone
        var res7 = SslCertificateEvaluator.Evaluate(endpoint, runtime, ValidProbe(now.AddDays(7)), now);
        res7.Alerts.Should().ContainSingle(a => a.NotificationType == NotificationType.SslExpiring);
        runtime.LastSslAlertDays.Should().Be(7);

        // 1 day -> triggers 1-day milestone
        var res1 = SslCertificateEvaluator.Evaluate(endpoint, runtime, ValidProbe(now.AddDays(1)), now);
        res1.Alerts.Should().ContainSingle(a => a.NotificationType == NotificationType.SslExpiring);
        runtime.LastSslAlertDays.Should().Be(1);

        // 0 days (expired) -> triggers 0-day milestone
        var res0 = SslCertificateEvaluator.Evaluate(endpoint, runtime, ValidProbe(now.AddHours(-2)), now);
        res0.Alerts.Should().ContainSingle(a => a.NotificationType == NotificationType.SslExpiring);
        runtime.LastSslAlertDays.Should().Be(0);

        // Renewed to 90 days -> resets LastSslAlertDays to null
        var resRenewed = SslCertificateEvaluator.Evaluate(endpoint, runtime, ValidProbe(now.AddDays(90)), now);
        resRenewed.Alerts.Should().BeEmpty();
        runtime.LastSslAlertDays.Should().BeNull();
    }

    [Fact]
    public void Evaluate_InvalidCertificate_EmitsSslInvalidOnce_UnlessIgnoreTlsErrors()
    {
        var now = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var strictEndpoint = CreateHttpsEndpoint(ignoreTlsErrors: false);
        var runtime = new MonitorRuntime { MonitorEndpointId = strictEndpoint.Id };
        var invalidProbe = new SslProbeResult(true, now.AddDays(60), IsValid: false, SslPolicyErrors.RemoteCertificateNameMismatch, "Hostname mismatch");

        var first = SslCertificateEvaluator.Evaluate(strictEndpoint, runtime, invalidProbe, now);
        first.Alerts.Should().ContainSingle(a => a.NotificationType == NotificationType.SslInvalid);
        runtime.SslIsValid.Should().BeFalse();

        // Repeated invalid probe does not spam SslInvalid
        var second = SslCertificateEvaluator.Evaluate(strictEndpoint, runtime, invalidProbe, now.AddHours(6));
        second.Alerts.Should().BeEmpty();

        // IgnoreTlsErrors skips SslInvalid while still tracking expiry
        var relaxedEndpoint = CreateHttpsEndpoint(ignoreTlsErrors: true);
        var relaxedRuntime = new MonitorRuntime { MonitorEndpointId = relaxedEndpoint.Id };
        var relaxedEval = SslCertificateEvaluator.Evaluate(relaxedEndpoint, relaxedRuntime, new SslProbeResult(true, now.AddDays(5), IsValid: false, SslPolicyErrors.RemoteCertificateChainErrors, "Self-signed"), now);
        relaxedEval.Alerts.Should().ContainSingle(a => a.NotificationType == NotificationType.SslExpiring);
        relaxedRuntime.SslExpiresAt.Should().Be(now.AddDays(5));
    }

    private static MonitorEndpoint CreateHttpsEndpoint(bool ignoreTlsErrors = false)
        => new()
        {
            Id = Guid.CreateVersion7(),
            Name = "Secure API",
            Url = "https://secure.example.com/health",
            IgnoreTlsErrors = ignoreTlsErrors,
        };

    private static SslProbeResult ValidProbe(DateTimeOffset expiresAt)
        => new(Connected: true, expiresAt, IsValid: true, SslPolicyErrors.None, ErrorMessage: null);
}
