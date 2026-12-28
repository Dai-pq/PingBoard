using System.Net;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PingBoard.Application.Features.Endpoints;
using PingBoard.Application.Interfaces;
using PingBoard.Application.Scheduling;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Monitoring;
using PingBoard.Infrastructure.Persistence;
using Xunit;

namespace PingBoard.IntegrationTests;

[Collection("Integration")]
public sealed class MonitoringPipelineIntegrationTests(PingBoardWebApplicationFactory factory)
{
    [Fact]
    public async Task HttpMonitorChecker_DefaultSsrfPolicy_BlocksLocalhostTarget()
    {
        await using var target = await StartMockTargetAsync();

        var checker = factory.Services.GetRequiredService<IMonitorChecker>();
        var endpoint = new MonitorEndpoint
        {
            Id = Guid.CreateVersion7(),
            Name = "Localhost SSRF Probe",
            Url = $"{target.BaseUrl}/ok",
            Method = "GET",
            ExpectedStatusCodes = "200-299",
            TimeoutSeconds = 5,
            IntervalSeconds = 60,
        };

        var outcome = await checker.CheckAsync(endpoint, DateTimeOffset.UtcNow, CancellationToken.None);

        outcome.IsSuccess.Should().BeFalse();
        outcome.ErrorType.Should().Be(ErrorType.SsrfBlocked);
    }

    [Fact]
    public async Task SchedulerAndWorkerPool_ExecuteLiveHttpCheckAgainstMockTarget_WhenPrivateNetworkAllowed()
    {
        await using var target = await StartMockTargetAsync();

        await using var privateFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("PINGBOARD_ALLOW_PRIVATE_NETWORK", "true");
            builder.UseSetting("PINGBOARD_WORKER_COUNT", "4");
        });

        using var httpClient = privateFactory.CreateClient();
        var liveResponse = await httpClient.GetAsync("/health/live");
        liveResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        Guid okEndpointId;
        Guid failEndpointId;
        await using (var scope = privateFactory.Services.CreateAsyncScope())
        {
            var endpointService = scope.ServiceProvider.GetRequiredService<IMonitorEndpointService>();

            var okCreated = await endpointService.CreateAsync(new UpsertMonitorEndpointRequest(
                Name: $"Live OK {Guid.NewGuid():N}",
                Url: $"{target.BaseUrl}/ok",
                Method: "GET",
                CustomHeaders: null,
                RequestBody: null,
                FollowRedirects: true,
                IgnoreTlsErrors: false,
                IntervalSeconds: 60,
                RetryIntervalSeconds: 15,
                TimeoutSeconds: 5,
                ExpectedStatusCodes: "200-299",
                LatencyThresholdMs: null,
                FailureThreshold: 3,
                SuccessThreshold: 2,
                DegradedThreshold: 3,
                IsPublic: false), CancellationToken.None);

            okCreated.Status.Should().Be(OperationStatus.Success);
            okEndpointId = okCreated.Value!.Id;

            var failCreated = await endpointService.CreateAsync(new UpsertMonitorEndpointRequest(
                Name: $"Live Fail {Guid.NewGuid():N}",
                Url: $"{target.BaseUrl}/fail",
                Method: "GET",
                CustomHeaders: null,
                RequestBody: null,
                FollowRedirects: true,
                IgnoreTlsErrors: false,
                IntervalSeconds: 60,
                RetryIntervalSeconds: 15,
                TimeoutSeconds: 5,
                ExpectedStatusCodes: "200-299",
                LatencyThresholdMs: null,
                FailureThreshold: 3,
                SuccessThreshold: 2,
                DegradedThreshold: 3,
                IsPublic: false), CancellationToken.None);

            failCreated.Status.Should().Be(OperationStatus.Success);
            failEndpointId = failCreated.Value!.Id;
        }

        // Wait for SchedulerService wake-up reload to pick up both endpoints
        var engine = privateFactory.Services.GetRequiredService<MonitorSchedulerEngine>();
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while ((!engine.TryGetEndpoint(okEndpointId, out _) || !engine.TryGetEndpoint(failEndpointId, out _))
               && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(50);
        }

        engine.TryGetEndpoint(okEndpointId, out _).Should().BeTrue();
        engine.TryGetEndpoint(failEndpointId, out _).Should().BeTrue();

        // Dispatch jobs through the real bounded channel and verify BatchWriterService persists to PostgreSQL
        var channels = privateFactory.Services.GetRequiredService<MonitoringChannels>();
        var now = DateTimeOffset.UtcNow;
        await channels.Jobs.Writer.WriteAsync(new CheckJob(okEndpointId, now));
        await channels.Jobs.Writer.WriteAsync(new CheckJob(failEndpointId, now));

        CheckResult? okResult = null;
        CheckResult? failResult = null;
        var persistDeadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while ((okResult is null || failResult is null) && DateTimeOffset.UtcNow < persistDeadline)
        {
            await using var checkScope = privateFactory.Services.CreateAsyncScope();
            var db = checkScope.ServiceProvider.GetRequiredService<PingBoardDbContext>();
            okResult = await db.CheckResults.AsNoTracking().FirstOrDefaultAsync(r => r.MonitorEndpointId == okEndpointId);
            failResult = await db.CheckResults.AsNoTracking().FirstOrDefaultAsync(r => r.MonitorEndpointId == failEndpointId);
            if (okResult is null || failResult is null)
            {
                await Task.Delay(100);
            }
        }

        okResult.Should().NotBeNull();
        okResult!.IsSuccess.Should().BeTrue();
        okResult.StatusCode.Should().Be(200);
        okResult.ErrorType.Should().Be(ErrorType.None);

        failResult.Should().NotBeNull();
        failResult!.IsSuccess.Should().BeFalse();
        failResult.StatusCode.Should().Be(500);
        failResult.ErrorType.Should().Be(ErrorType.StatusMismatch);
    }

    private static async Task<MockTargetHost> StartMockTargetAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();

        app.MapGet("/ok", () => Results.Ok(new { status = "ok" }));
        app.MapGet("/fail", () => Results.StatusCode(StatusCodes.Status500InternalServerError));

        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.First();

        return new MockTargetHost(app, address.TrimEnd('/'));
    }

    private sealed class MockTargetHost(WebApplication app, string baseUrl) : IAsyncDisposable
    {
        public string BaseUrl { get; } = baseUrl;

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
