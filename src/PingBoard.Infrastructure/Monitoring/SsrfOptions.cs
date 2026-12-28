namespace PingBoard.Infrastructure.Monitoring;

public sealed class SsrfOptions
{
    public const string AllowPrivateNetworkEnvVar = "PINGBOARD_ALLOW_PRIVATE_NETWORK";

    public bool AllowPrivateNetwork { get; set; }

    public int MaxRedirects { get; set; } = 5;

    public int MaxResponseBodyBytes { get; set; } = 64 * 1024;
}
