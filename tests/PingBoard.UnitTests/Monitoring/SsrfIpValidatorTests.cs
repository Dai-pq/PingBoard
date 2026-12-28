using System.Net;
using System.Net.Sockets;
using AwesomeAssertions;
using Microsoft.Extensions.Options;
using PingBoard.Infrastructure.Monitoring;
using Xunit;

namespace PingBoard.UnitTests.Monitoring;

public sealed class SsrfIpValidatorTests
{
    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("0.255.255.255")]
    [InlineData("10.0.0.1")]
    [InlineData("100.64.0.1")]
    [InlineData("100.127.255.254")]
    [InlineData("127.0.0.1")]
    [InlineData("127.255.255.254")]
    [InlineData("169.254.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.254")]
    [InlineData("192.0.0.1")]
    [InlineData("192.168.1.10")]
    [InlineData("198.18.0.1")]
    [InlineData("198.19.255.254")]
    [InlineData("224.0.0.1")]
    [InlineData("240.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("fc00::1")]
    [InlineData("fd00:ec2::254")]
    [InlineData("fe80::1")]
    [InlineData("ff02::1")]
    [InlineData("64:ff9b::1.1.1.1")]
    [InlineData("64:ff9b::169.254.169.254")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:10.0.0.5")]
    [InlineData("::ffff:169.254.169.254")]
    public void IsBlocked_DefaultPolicy_BlocksAllRestrictedRanges(string ipString)
    {
        var ip = IPAddress.Parse(ipString);

        SsrfIpValidator.IsBlocked(ip, allowPrivateNetwork: false).Should().BeTrue();
    }

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("8.8.8.8")]
    [InlineData("93.184.216.34")]
    [InlineData("100.63.255.255")]
    [InlineData("100.128.0.1")]
    [InlineData("172.15.255.255")]
    [InlineData("172.32.0.1")]
    [InlineData("192.0.2.1")]
    [InlineData("198.17.255.255")]
    [InlineData("198.20.0.1")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("::ffff:8.8.8.8")]
    public void IsBlocked_DefaultPolicy_AllowsPublicAddresses(string ipString)
    {
        var ip = IPAddress.Parse(ipString);

        SsrfIpValidator.IsBlocked(ip, allowPrivateNetwork: false).Should().BeFalse();
    }

    [Theory]
    [InlineData("169.254.169.254")]
    [InlineData("::ffff:169.254.169.254")]
    [InlineData("fd00:ec2::254")]
    [InlineData("64:ff9b::169.254.169.254")]
    public void IsBlocked_AllowPrivateNetwork_StillBlocksCloudMetadata(string ipString)
    {
        var ip = IPAddress.Parse(ipString);

        SsrfIpValidator.IsBlocked(ip, allowPrivateNetwork: true).Should().BeTrue();
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.5")]
    [InlineData("192.168.1.20")]
    [InlineData("::1")]
    [InlineData("fd12:3456::1")]
    public void IsBlocked_AllowPrivateNetwork_AllowsPrivateNonMetadataAddresses(string ipString)
    {
        var ip = IPAddress.Parse(ipString);

        SsrfIpValidator.IsBlocked(ip, allowPrivateNetwork: true).Should().BeFalse();
    }

    [Fact]
    public async Task ConnectTcpAsync_RejectsHostIfAnyResolvedIpIsBlocked()
    {
        var connectCalled = false;
        var callback = new SsrfSafeConnectCallback(
            Options.Create(new SsrfOptions { AllowPrivateNetwork = false }),
            dnsResolver: (_, _) => Task.FromResult(new[]
            {
                IPAddress.Parse("93.184.216.34"),
                IPAddress.Parse("::ffff:127.0.0.1"),
            }),
            tcpConnector: (_, _, _) =>
            {
                connectCalled = true;
                return ValueTask.FromResult<Stream>(new MemoryStream());
            });

        var act = async () => await callback.ConnectTcpAsync("dual.example.com", 443, CancellationToken.None);

        await act.Should().ThrowAsync<SsrfBlockedException>();
        connectCalled.Should().BeFalse();
    }

    [Fact]
    public async Task ConnectTcpAsync_TriesIpv4BeforeIpv6AndFallsBackOnFailure()
    {
        var attempted = new List<IPAddress>();
        var ipv6 = IPAddress.Parse("2606:4700:4700::1111");
        var ipv4 = IPAddress.Parse("1.1.1.1");

        var callback = new SsrfSafeConnectCallback(
            Options.Create(new SsrfOptions { AllowPrivateNetwork = false }),
            dnsResolver: (_, _) => Task.FromResult(new[] { ipv6, ipv4 }),
            tcpConnector: (ip, _, _) =>
            {
                attempted.Add(ip);
                if (ip.Equals(ipv4))
                {
                    throw new SocketException((int)SocketError.ConnectionRefused);
                }

                return ValueTask.FromResult<Stream>(new MemoryStream());
            });

        await using var stream = await callback.ConnectTcpAsync("dualstack.example.com", 443, CancellationToken.None);

        stream.Should().NotBeNull();
        attempted.Should().Equal(ipv4, ipv6);
    }

    [Fact]
    public async Task ConnectTcpAsync_AllowPrivateNetwork_StillBlocksMetadataLiteral()
    {
        var callback = new SsrfSafeConnectCallback(
            Options.Create(new SsrfOptions { AllowPrivateNetwork = true }),
            dnsResolver: (_, _) => throw new InvalidOperationException("DNS should not be called for IP literal."));

        var act = async () => await callback.ConnectTcpAsync("169.254.169.254", 80, CancellationToken.None);

        await act.Should().ThrowAsync<SsrfBlockedException>();
    }
}
