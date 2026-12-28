namespace PingBoard.Application.Interfaces;

/// <summary>
/// Triggers an immediate out-of-band SSL certificate inspection when an HTTPS endpoint is created or its URL changes.
/// </summary>
public interface ISslCheckTrigger
{
    void RequestCheck(Guid monitorEndpointId);
}
