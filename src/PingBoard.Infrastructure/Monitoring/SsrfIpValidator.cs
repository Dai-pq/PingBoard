using System.Net;
using System.Net.Sockets;

namespace PingBoard.Infrastructure.Monitoring;

/// <summary>
/// Validates resolved IP addresses and URL schemes against SSRF blocklists.
/// Cloud metadata addresses (<c>169.254.169.254</c> and <c>fd00:ec2::254</c>) are always blocked
/// regardless of <see cref="SsrfOptions.AllowPrivateNetwork"/>.
/// </summary>
public static class SsrfIpValidator
{
    private static readonly IPAddress AwsIpv4Metadata = IPAddress.Parse("169.254.169.254");
    private static readonly IPAddress AwsIpv6Metadata = IPAddress.Parse("fd00:ec2::254");

    public static bool IsAllowedScheme(string? scheme)
        => string.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
           || string.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    public static IPAddress Normalize(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
    }

    public static bool IsBlocked(IPAddress address, bool allowPrivateNetwork)
    {
        var ip = Normalize(address);

        if (IsAlwaysBlockedMetadata(ip))
        {
            return true;
        }

        if (allowPrivateNetwork)
        {
            return false;
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            return IsBlockedIpv4(ip);
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return IsBlockedIpv6(ip);
        }

        return true;
    }

    public static bool TryValidateAll(
        IEnumerable<IPAddress> addresses,
        bool allowPrivateNetwork,
        out IPAddress? blockedAddress)
    {
        ArgumentNullException.ThrowIfNull(addresses);

        foreach (var address in addresses)
        {
            var normalized = Normalize(address);
            if (IsBlocked(normalized, allowPrivateNetwork))
            {
                blockedAddress = normalized;
                return false;
            }
        }

        blockedAddress = null;
        return true;
    }

    public static IReadOnlyList<IPAddress> OrderIpv4First(IEnumerable<IPAddress> addresses)
    {
        ArgumentNullException.ThrowIfNull(addresses);

        var ipv4 = new List<IPAddress>();
        var ipv6 = new List<IPAddress>();
        var seen = new HashSet<IPAddress>();

        foreach (var raw in addresses)
        {
            var normalized = Normalize(raw);
            if (!seen.Add(normalized))
            {
                continue;
            }

            if (normalized.AddressFamily == AddressFamily.InterNetwork)
            {
                ipv4.Add(normalized);
            }
            else if (normalized.AddressFamily == AddressFamily.InterNetworkV6)
            {
                ipv6.Add(normalized);
            }
        }

        ipv4.AddRange(ipv6);
        return ipv4;
    }

    private static bool IsAlwaysBlockedMetadata(IPAddress ip)
    {
        if (ip.Equals(AwsIpv4Metadata) || ip.Equals(AwsIpv6Metadata))
        {
            return true;
        }

        // Also block NAT64-embedded 169.254.169.254 (64:ff9b::169.254.169.254)
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            Span<byte> bytes = stackalloc byte[16];
            if (ip.TryWriteBytes(bytes, out _) && IsNat64Prefix(bytes)
                && bytes[12] == 169 && bytes[13] == 254 && bytes[14] == 169 && bytes[15] == 254)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsBlockedIpv4(IPAddress ip)
    {
        Span<byte> b = stackalloc byte[4];
        if (!ip.TryWriteBytes(b, out _))
        {
            return true;
        }

        return b[0] == 0                                          // 0.0.0.0/8
            || b[0] == 10                                         // 10.0.0.0/8
            || (b[0] == 100 && (b[1] & 0xC0) == 64)               // 100.64.0.0/10 (CGNAT)
            || b[0] == 127                                        // 127.0.0.0/8 (Loopback)
            || (b[0] == 169 && b[1] == 254)                       // 169.254.0.0/16 (Link-local & Metadata)
            || (b[0] == 172 && (b[1] & 0xF0) == 16)               // 172.16.0.0/12
            || (b[0] == 192 && b[1] == 0 && b[2] == 0)            // 192.0.0.0/24
            || (b[0] == 192 && b[1] == 168)                       // 192.168.0.0/16
            || (b[0] == 198 && (b[1] & 0xFE) == 18)               // 198.18.0.0/15 (Benchmarking)
            || b[0] >= 224;                                       // 224.0.0.0/4, 240.0.0.0/4, 255.255.255.255/32
    }

    private static bool IsBlockedIpv6(IPAddress ip)
    {
        if (ip.Equals(IPAddress.IPv6None) || ip.Equals(IPAddress.IPv6Loopback))
        {
            return true; // ::/128, ::1/128
        }

        Span<byte> b = stackalloc byte[16];
        if (!ip.TryWriteBytes(b, out _))
        {
            return true;
        }

        return (b[0] & 0xFE) == 0xFC                              // fc00::/7 (Unique Local)
            || (b[0] == 0xFE && (b[1] & 0xC0) == 0x80)            // fe80::/10 (Link-local)
            || b[0] == 0xFF                                       // ff00::/8 (Multicast)
            || IsNat64Prefix(b);                                  // 64:ff9b::/96 (NAT64)
    }

    private static bool IsNat64Prefix(ReadOnlySpan<byte> b)
        => b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B
           && b[4] == 0 && b[5] == 0 && b[6] == 0 && b[7] == 0
           && b[8] == 0 && b[9] == 0 && b[10] == 0 && b[11] == 0;
}
