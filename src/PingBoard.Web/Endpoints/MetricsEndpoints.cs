using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Monitoring;
using PingBoard.Infrastructure.Persistence;

namespace PingBoard.Web.Endpoints;

public static class MetricsEndpoints
{
    public static IEndpointRouteBuilder MapPingBoardMetricsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/metrics", HandleMetricsAsync)
            .RequireAuthorization();

        return endpoints;
    }

    private static async Task<IResult> HandleMetricsAsync(
        MonitoringMetrics metrics,
        MonitoringChannels channels,
        CanaryOutageGuard canaryGuard,
        ISchedulerHeartbeat heartbeat,
        TimeProvider timeProvider,
        PingBoardDbContext dbContext,
        CancellationToken ct)
    {
        var outboxPending = await dbContext.Notifications
            .AsNoTracking()
            .CountAsync(n => n.Status == NotificationStatus.Pending || n.Status == NotificationStatus.Sending, ct);

        var heartbeatAgeSeconds = Math.Max(0, (timeProvider.GetUtcNow() - heartbeat.LastTickUtc).TotalSeconds);
        var jobDepth = channels.Jobs.Reader.CanCount ? channels.Jobs.Reader.Count : 0;
        var resultDepth = channels.Results.Reader.CanCount ? channels.Results.Reader.Count : 0;
        var outageActive = canaryGuard.IsLocalNetworkOutage ? 1 : 0;

        var sb = new StringBuilder(512);
        sb.AppendLine("# HELP pingboard_skipped_inflight_total Total checks skipped by In-Flight Guard.");
        sb.AppendLine("# TYPE pingboard_skipped_inflight_total counter");
        sb.AppendLine(CultureInfo.InvariantCulture, $"pingboard_skipped_inflight_total {metrics.SkippedInFlightTotal}");

        sb.AppendLine("# HELP pingboard_checks_total Total completed monitor checks.");
        sb.AppendLine("# TYPE pingboard_checks_total counter");
        sb.AppendLine(CultureInfo.InvariantCulture, $"pingboard_checks_total{{result=\"success\"}} {metrics.ChecksSuccessTotal}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"pingboard_checks_total{{result=\"failure\"}} {metrics.ChecksFailureTotal}");

        sb.AppendLine("# HELP pingboard_inflight_checks Currently executing monitor worker checks.");
        sb.AppendLine("# TYPE pingboard_inflight_checks gauge");
        sb.AppendLine(CultureInfo.InvariantCulture, $"pingboard_inflight_checks {metrics.ActiveWorkers}");

        sb.AppendLine("# HELP pingboard_job_channel_depth Queued check jobs waiting for workers.");
        sb.AppendLine("# TYPE pingboard_job_channel_depth gauge");
        sb.AppendLine(CultureInfo.InvariantCulture, $"pingboard_job_channel_depth {jobDepth}");

        sb.AppendLine("# HELP pingboard_result_channel_depth Check outcomes waiting for BatchWriter.");
        sb.AppendLine("# TYPE pingboard_result_channel_depth gauge");
        sb.AppendLine(CultureInfo.InvariantCulture, $"pingboard_result_channel_depth {resultDepth}");

        sb.AppendLine("# HELP pingboard_outbox_pending Pending or in-flight alert notifications in outbox.");
        sb.AppendLine("# TYPE pingboard_outbox_pending gauge");
        sb.AppendLine(CultureInfo.InvariantCulture, $"pingboard_outbox_pending {outboxPending}");

        sb.AppendLine("# HELP pingboard_local_outage_active Canary Outage Guard status (1 = local outage active).");
        sb.AppendLine("# TYPE pingboard_local_outage_active gauge");
        sb.AppendLine(CultureInfo.InvariantCulture, $"pingboard_local_outage_active {outageActive}");

        sb.AppendLine("# HELP pingboard_scheduler_heartbeat_age_seconds Age in seconds since last scheduler heartbeat.");
        sb.AppendLine("# TYPE pingboard_scheduler_heartbeat_age_seconds gauge");
        sb.AppendLine(CultureInfo.InvariantCulture, $"pingboard_scheduler_heartbeat_age_seconds {heartbeatAgeSeconds:F2}");

        return Results.Text(sb.ToString(), "text/plain; version=0.0.4; charset=utf-8");
    }
}
