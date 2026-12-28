using PingBoard.Application.Interfaces;

namespace PingBoard.Infrastructure.Monitoring;

public sealed class MonitorEventPublisher : IMonitorEventPublisher
{
    public event EventHandler? MonitorsUpdated;

    public void PublishMonitorsUpdated()
    {
        MonitorsUpdated?.Invoke(this, EventArgs.Empty);
    }
}
