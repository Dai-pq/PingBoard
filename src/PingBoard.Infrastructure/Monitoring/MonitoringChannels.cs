using System.Threading.Channels;
using Microsoft.Extensions.Options;
using PingBoard.Application.Scheduling;

namespace PingBoard.Infrastructure.Monitoring;

/// <summary>
/// Bounded in-memory pipelines decoupling Scheduler -> WorkerPool -> BatchWriter/IncidentEvaluator.
/// </summary>
public sealed class MonitoringChannels
{
    public MonitoringChannels(IOptions<SchedulerOptions> options)
    {
        var opts = options.Value;

        Jobs = Channel.CreateBounded<CheckJob>(new BoundedChannelOptions(Math.Max(1, opts.JobChannelCapacity))
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleWriter = true,
            SingleReader = false,
        });

        Results = Channel.CreateBounded<CheckOutcome>(new BoundedChannelOptions(Math.Max(1, opts.ResultChannelCapacity))
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleWriter = false,
            SingleReader = true,
        });
    }

    public Channel<CheckJob> Jobs { get; }

    public Channel<CheckOutcome> Results { get; }
}
