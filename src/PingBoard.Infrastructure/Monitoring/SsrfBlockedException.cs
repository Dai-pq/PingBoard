using System.Net;

namespace PingBoard.Infrastructure.Monitoring;

public sealed class SsrfBlockedException : Exception
{
    public SsrfBlockedException()
    {
    }

    public SsrfBlockedException(string message)
        : base(message)
    {
    }

    public SsrfBlockedException(string message, IPAddress? blockedAddress)
        : base(message)
    {
        BlockedAddress = blockedAddress;
    }

    public SsrfBlockedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public IPAddress? BlockedAddress { get; }
}
