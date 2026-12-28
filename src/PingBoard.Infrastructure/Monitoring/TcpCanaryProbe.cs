using System.Globalization;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PingBoard.Application.Interfaces;

namespace PingBoard.Infrastructure.Monitoring;

/// <summary>
/// Performs fast TCP reachability probes against configured canary targets (e.g. 1.1.1.1:443, 8.8.8.8:53).
/// Returns <c>true</c> if at least one canary is reachable; <c>false</c> when all fail.
/// </summary>
public sealed class TcpCanaryProbe(
    IOptions<CanaryOptions> options,
    TimeProvider timeProvider,
    ILogger<TcpCanaryProbe> logger) : ICanaryProbe
{
    public async Task<bool> IsNetworkReachableAsync(CancellationToken cancellationToken)
    {
        var endpoints = ParseTargets(options.Value.Targets);
        if (endpoints.Count == 0)
        {
            return true;
        }

        var timeout = TimeSpan.FromSeconds(Math.Clamp(options.Value.ProbeTimeoutSeconds, 1, 10));
        var probeTasks = endpoints.Select(ep => ProbeSingleAsync(ep.Host, ep.Port, timeout, cancellationToken));
        var results = await Task.WhenAll(probeTasks);

        var reachable = Array.Exists(results, static ok => ok);
        if (!reachable)
        {
            logger.LogWarning("All {Count} canary TCP probes failed ({Targets}).", endpoints.Count, options.Value.Targets);
        }

        return reachable;
    }

    internal static IReadOnlyList<(string Host, int Port)> ParseTargets(string? rawTargets)
    {
        if (string.IsNullOrWhiteSpace(rawTargets))
        {
            return [];
        }

        var list = new List<(string Host, int Port)>();
        foreach (var entry in rawTargets.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var lastColon = entry.LastIndexOf(':');
            if (lastColon <= 0 || lastColon >= entry.Length - 1)
            {
                continue;
            }

            var host = entry[..lastColon].Trim().Trim('[', ']');
            var portText = entry[(lastColon + 1)..].Trim();
            if (!string.IsNullOrWhiteSpace(host)
                && int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                && port is > 0 and <= 65535)
            {
                list.Add((host, port));
            }
        }

        return list;
    }

    private async Task<bool> ProbeSingleAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var timeoutCts = new CancellationTokenSource(timeout, timeProvider);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        using var tcpClient = new TcpClient();

        try
        {
            await tcpClient.ConnectAsync(host, port, linkedCts.Token);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or IOException)
        {
            return false;
        }
    }
}
