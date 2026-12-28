namespace PingBoard.Application.Interfaces;

/// <summary>
/// Publishes lightweight notifications when monitor states or check results are persisted
/// so real-time UI subscribers (Blazor Admin Dashboard) can refresh with debouncing.
/// </summary>
public interface IMonitorEventPublisher
{
    event EventHandler? MonitorsUpdated;

    void PublishMonitorsUpdated();
}
