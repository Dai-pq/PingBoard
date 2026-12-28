using System.Diagnostics;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PingBoard.Application.Scheduling;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Monitoring;
using PingBoard.Infrastructure.Persistence;
using Xunit;

namespace PingBoard.IntegrationTests;

[Collection("Integration")]
public sealed class LoadTest500EndpointsIntegrationTests(PingBoardWebApplicationFactory factory)
{
    [Fact]
    public async Task Pipeline_Handles500ConcurrentEndpoints_EndToEndWithinMemoryAndTimeBudgets()
    {
        const int endpointCount = 500;
        await using var target = await StartFastMockTargetAsync();

        await using var loadFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("PINGBOARD_ALLOW_PRIVATE_NETWORK", "true");
            builder.UseSetting("PINGBOARD_CANARY_ENABLED", "false");
            builder.UseSetting("PINGBOARD_WORKER_COUNT", "100");
        });

        using var warmupClient = loadFactory.CreateClient();
        (await warmupClient.GetAsync("/health/live")).EnsureSuccessStatusCode();

        var now = DateTimeOffset.UtcNow;
        var ids = new List<Guid>(endpointCount);
        await using (var scope = loadFactory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            var endpoints = new List<MonitorEndpoint>(endpointCount);

            for (var i = 0; i < endpointCount; i++)
            {
                var id = Guid.CreateVersion7();
                ids.Add(id);
                endpoints.Add(new MonitorEndpoint
                {
                    Id = id,
                    Name = $"LoadTarget-{i:D3}",
                    Url = $"{target.BaseUrl}/endpoint/{i}",
                    Method = "GET",
                    ExpectedStatusCodes = "200",
                    IntervalSeconds = 60,
                    RetryIntervalSeconds = 15,
                    TimeoutSeconds = 10,
                    CreatedAt = now,
                    UpdatedAt = now,
                    Runtime = new MonitorRuntime
                    {
                        MonitorEndpointId = id,
                        State = MonitorState.Unknown,
                        UpdatedAt = now,
                    },
                });
            }

            db.MonitorEndpoints.AddRange(endpoints);
            await db.SaveChangesAsync();
        }

        // Trigger Scheduler reload and wait until all 500 endpoints are loaded into snapshot
        var engine = loadFactory.Services.GetRequiredService<MonitorSchedulerEngine>();
        engine.NotifyEndpointsChanged();

        var loadDeadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (!ids.All(id => engine.TryGetEndpoint(id, out _)) && DateTimeOffset.UtcNow < loadDeadline)
        {
            await Task.Delay(50);
        }

        ids.All(id => engine.TryGetEndpoint(id, out _)).Should().BeTrue();

        // Dispatch all 500 jobs concurrently through BoundedChannel(1000) -> 100 Workers -> BatchWriter -> PostgreSQL 17
        var channels = loadFactory.Services.GetRequiredService<MonitoringChannels>();
        var sw = Stopwatch.StartNew();
        var scheduledAt = DateTimeOffset.UtcNow;
        foreach (var id in ids)
        {
            await channels.Jobs.Writer.WriteAsync(new CheckJob(id, scheduledAt));
        }

        var distinctPersistedCount = 0;
        var finishDeadline = DateTimeOffset.UtcNow.AddSeconds(20);
        while (distinctPersistedCount < endpointCount && DateTimeOffset.UtcNow < finishDeadline)
        {
            await using var verifyScope = loadFactory.Services.CreateAsyncScope();
            var db = verifyScope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            distinctPersistedCount = await db.CheckResults
                .AsNoTracking()
                .Where(r => ids.Contains(r.MonitorEndpointId))
                .Select(r => r.MonitorEndpointId)
                .Distinct()
                .CountAsync();

            if (distinctPersistedCount < endpointCount)
            {
                await Task.Delay(150);
            }
        }

        sw.Stop();
        distinctPersistedCount.Should().Be(endpointCount);
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(20));

        await using (var finalScope = loadFactory.Services.CreateAsyncScope())
        {
            var db = finalScope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            var upCount = await db.MonitorRuntimes
                .AsNoTracking()
                .CountAsync(r => ids.Contains(r.MonitorEndpointId) && r.State == MonitorState.Up);

            upCount.Should().Be(endpointCount);
        }

        // Verify managed heap stays well under 300 MB app memory budget
        var managedHeapMb = GC.GetTotalMemory(forceFullCollection: false) / (1024.0 * 1024.0);
        managedHeapMb.Should().BeLessThan(300.0);
    }

    private static async Task<FastTargetHost> StartFastMockTargetAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();

        app.MapGet("/endpoint/{id:int}", (int id) => Results.Ok(new { id, status = "ok" }));

        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.First();

        return new FastTargetHost(app, address.TrimEnd('/'));
    }

    private sealed class FastTargetHost(WebApplication app, string baseUrl) : IAsyncDisposable
    {
        public string BaseUrl { get; } = baseUrl;

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
