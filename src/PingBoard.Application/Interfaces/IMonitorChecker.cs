using PingBoard.Application.Scheduling;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;

namespace PingBoard.Application.Interfaces;

public interface IMonitorChecker
{
    MonitorType SupportedType { get; }

    Task<CheckOutcome> CheckAsync(MonitorEndpoint endpoint, DateTimeOffset scheduledAtUtc, CancellationToken cancellationToken);
}
