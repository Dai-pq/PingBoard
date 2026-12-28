namespace PingBoard.Application.Interfaces;

/// <summary>
/// Notifies the monitoring scheduler when endpoint definitions change or when a check completes
/// so the priority queue can wake up immediately or apply Fast-Retry scheduling.
/// </summary>
public interface IMonitorScheduleNotifier
{
    void NotifyEndpointsChanged();

    void NotifyCheckCompleted(Guid monitorEndpointId, bool isSuccess);
}
