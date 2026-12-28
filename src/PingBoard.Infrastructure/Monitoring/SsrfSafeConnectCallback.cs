using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Options;

namespace PingBoard.Infrastructure.Monitoring;

/// <summary>
/// Socket-level SSRF guard used by <see cref="SocketsHttpHandler.ConnectCallback"/>
/// and TLS certificate probing. Resolves DNS once, validates every returned IP
/// (normalizing IPv4-mapped IPv6), and connects directly to validated IPs IPv4-first.
/// </summary>
public sealed class SsrfSafeConnectCallback
{
    private readonly IOptions<SsrfOptions> _options;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _dnsResolver;
    private readonly Func<IPAddress, int, CancellationToken, ValueTask<Stream>> _tcpConnector;

    public SsrfSafeConnectCallback(IOptions<SsrfOptions> options)
        : this(options, DefaultDnsResolveAsync, DefaultConnectTcpAsync)
    {
    }

    internal SsrfSafeConnectCallback(
        IOptions<SsrfOptions> options,
        Func<string, CancellationToken, Task<IPAddress[]>> dnsResolver,
        Func<IPAddress, int, CancellationToken, ValueTask<Stream>>? tcpConnector = null)
    {
        _options = options;
        _dnsResolver = dnsResolver;
        _tcpConnector = tcpConnector ?? DefaultConnectTcpAsync;
    }

    public ValueTask<Stream> ConnectAsync(
        SocketsHttpConnectionContext context,
        CancellationToken cancellationToken)
        => ConnectTcpAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, cancellationToken);

    public async ValueTask<Stream> ConnectTcpAsync(
        string host,
        int port,
        CancellationToken cancellationToken)
    {
        var trimmedHost = host.Trim().Trim('[', ']');
        IPAddress[] resolvedAddresses;

        if (IPAddress.TryParse(trimmedHost, out var literalAddress))
        {
            resolvedAddresses = [literalAddress];
        }
        else
        {
            resolvedAddresses = await _dnsResolver(trimmedHost, cancellationToken);
            if (resolvedAddresses.Length == 0)
            {
                throw new SocketException((int)SocketError.HostNotFound);
            }
        }

        var allowPrivate = _options.Value.AllowPrivateNetwork;
        if (!SsrfIpValidator.TryValidateAll(resolvedAddresses, allowPrivate, out var blockedIp))
        {
            throw new SsrfBlockedException(
                $"SSRF policy blocked connection to '{trimmedHost}' (resolved IP '{blockedIp}').",
                blockedIp);
        }

        var orderedAddresses = SsrfIpValidator.OrderIpv4First(resolvedAddresses);
        if (orderedAddresses.Count == 0)
        {
            throw new SocketException((int)SocketError.HostNotFound);
        }

        Exception? lastException = null;
        foreach (var address in orderedAddresses)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await _tcpConnector(address, port, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                lastException = ex;
            }
        }

        if (lastException is not null)
        {
            ExceptionDispatchInfo.Capture(lastException).Throw();
        }

        throw new SocketException((int)SocketError.HostUnreachable);
    }

    private static Task<IPAddress[]> DefaultDnsResolveAsync(string host, CancellationToken cancellationToken)
        => Dns.GetHostAddressesAsync(host, cancellationToken);

    private static async ValueTask<Stream> DefaultConnectTcpAsync(
        IPAddress address,
        int port,
        CancellationToken cancellationToken)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
        {
            NoDelay = true,
        };

        try
        {
            await socket.ConnectAsync(address, port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
