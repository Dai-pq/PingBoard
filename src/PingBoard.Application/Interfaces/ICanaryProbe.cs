namespace PingBoard.Application.Interfaces;

public interface ICanaryProbe
{
    Task<bool> IsNetworkReachableAsync(CancellationToken cancellationToken);
}
