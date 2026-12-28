using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Persistence;

namespace PingBoard.Infrastructure.Monitoring;

public sealed class SslCheckTrigger : ISslCheckTrigger
{
    public Channel<Guid> Channel { get; } = System.Threading.Channels.Channel.CreateBounded<Guid>(
        new BoundedChannelOptions(500)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

    public void RequestCheck(Guid monitorEndpointId)
    {
        Channel.Writer.TryWrite(monitorEndpointId);
    }
}

/// <summary>
/// Periodically inspects SSL/TLS certificates for all active HTTPS endpoints every 6 hours
/// (max 10 concurrent probes) and handles immediate triggers on endpoint create/URL update.
/// </summary>
public sealed class SslCertificateCheckService(
    IServiceScopeFactory scopeFactory,
    SslCertificateProbe probe,
    SslCheckTrigger trigger,
    TimeProvider timeProvider,
    ILogger<SslCertificateCheckService> logger) : BackgroundService
{
    private const int MaxConcurrency = 10;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("SslCertificateCheckService started (interval=6h, maxConcurrency={Max}).", MaxConcurrency);

        var periodicTask = RunPeriodicSweepLoopAsync(stoppingToken);
        var onDemandTask = RunOnDemandLoopAsync(stoppingToken);

        await Task.WhenAll(periodicTask, onDemandTask);
    }

    internal async Task CheckEndpointByIdAsync(Guid endpointId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();

        var endpoint = await dbContext.MonitorEndpoints
            .Include(e => e.Runtime)
            .Include(e => e.Channels)
                .ThenInclude(c => c.AlertChannel)
            .SingleOrDefaultAsync(e => e.Id == endpointId && !e.IsDeleted && !e.IsPaused, cancellationToken);

        if (endpoint is null
            || !Uri.TryCreate(endpoint.Url, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var probeResult = await probe.ProbeAsync(uri, cancellationToken);
        var now = timeProvider.GetUtcNow();

        var runtime = endpoint.Runtime;
        if (runtime is null)
        {
            runtime = new MonitorRuntime { MonitorEndpointId = endpoint.Id, UpdatedAt = now };
            endpoint.Runtime = runtime;
            dbContext.MonitorRuntimes.Add(runtime);
        }

        var evaluation = SslCertificateEvaluator.Evaluate(endpoint, runtime, probeResult, now);
        foreach (var alert in evaluation.Alerts)
        {
            EnqueueSslNotifications(dbContext, endpoint, alert);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task RunPeriodicSweepLoopAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CheckInterval, timeProvider);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepAllHttpsEndpointsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error during periodic SSL certificate sweep.");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task RunOnDemandLoopAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var endpointId in trigger.Channel.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await CheckEndpointByIdAsync(endpointId, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "On-demand SSL check failed for monitor {MonitorId}.", endpointId);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown
        }
    }

    private async Task SweepAllHttpsEndpointsAsync(CancellationToken cancellationToken)
    {
        List<Guid> httpsEndpointIds;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            httpsEndpointIds = await dbContext.MonitorEndpoints
                .AsNoTracking()
                .Where(e => !e.IsDeleted && !e.IsPaused && EF.Functions.ILike(e.Url, "https://%"))
                .Select(e => e.Id)
                .ToListAsync(cancellationToken);
        }

        if (httpsEndpointIds.Count == 0)
        {
            return;
        }

        using var semaphore = new SemaphoreSlim(MaxConcurrency, MaxConcurrency);
        var tasks = httpsEndpointIds.Select(async id =>
        {
            await semaphore.WaitAsync(cancellationToken);
            try
            {
                await CheckEndpointByIdAsync(id, cancellationToken);
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks);
    }

    private static void EnqueueSslNotifications(
        PingBoardDbContext dbContext,
        MonitorEndpoint endpoint,
        IncidentAlertPayload alert)
    {
        var payloadJson = JsonSerializer.Serialize(alert);
        foreach (var link in endpoint.Channels)
        {
            if (link.AlertChannel is not { IsEnabled: true })
            {
                continue;
            }

            dbContext.Notifications.Add(new Notification
            {
                MonitorEndpointId = endpoint.Id,
                IncidentId = null,
                AlertChannelId = link.AlertChannelId,
                Type = alert.NotificationType,
                Status = NotificationStatus.Pending,
                Attempts = 0,
                NextRetryAt = alert.OccurredAtUtc,
                PayloadJson = payloadJson,
                CreatedAt = alert.OccurredAtUtc,
                UpdatedAt = alert.OccurredAtUtc,
            });
        }
    }
}
