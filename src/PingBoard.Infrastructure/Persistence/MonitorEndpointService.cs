using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PingBoard.Application.Features.Endpoints;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;
using PingBoard.Domain.Enums;
using PingBoard.Infrastructure.Persistence;

namespace PingBoard.Infrastructure.Persistence;

public sealed class MonitorEndpointService(
    PingBoardDbContext dbContext,
    ISecretProtector secretProtector,
    TimeProvider timeProvider,
    IMonitorScheduleNotifier scheduleNotifier,
    ISslCheckTrigger sslCheckTrigger) : IMonitorEndpointService
{
    public async Task<IReadOnlyList<MonitorEndpointSummaryDto>> ListAsync(CancellationToken cancellationToken)
    {
        return await dbContext.MonitorEndpoints
            .AsNoTracking()
            .Where(e => !e.IsDeleted)
            .OrderBy(e => e.Name)
            .Select(e => new MonitorEndpointSummaryDto(
                e.Id,
                e.Name,
                e.Url,
                e.Type,
                e.Method,
                e.IntervalSeconds,
                e.TimeoutSeconds,
                e.ExpectedStatusCodes,
                e.LatencyThresholdMs,
                e.IsPaused,
                e.IsPublic,
                e.Runtime != null ? e.Runtime.State : MonitorState.Unknown,
                e.Runtime != null ? e.Runtime.LastLatencyMs : null,
                e.Runtime != null ? e.Runtime.LastCheckedAt : null,
                e.Version))
            .ToListAsync(cancellationToken);
    }

    public async Task<MonitorEndpointDetailDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var entity = await dbContext.MonitorEndpoints
            .AsNoTracking()
            .Include(e => e.Runtime)
            .SingleOrDefaultAsync(e => e.Id == id && !e.IsDeleted, cancellationToken);

        return entity is null ? null : MapDetail(entity);
    }

    public async Task<OperationResult<MonitorEndpointDetailDto>> CreateAsync(
        UpsertMonitorEndpointRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = MonitorEndpointValidator.Validate(request);
        if (validationError is not null)
        {
            return new OperationResult<MonitorEndpointDetailDto>(OperationStatus.ValidationError, ErrorMessage: validationError);
        }

        var now = timeProvider.GetUtcNow();
        var endpointId = Guid.CreateVersion7();
        var entity = new MonitorEndpoint
        {
            Id = endpointId,
            Name = request.Name.Trim(),
            Url = request.Url.Trim(),
            Type = MonitorType.Http,
            Method = request.Method.Trim().ToUpperInvariant(),
            EncryptedHeaders = EncryptHeaders(request.CustomHeaders),
            RequestBody = request.RequestBody,
            FollowRedirects = request.FollowRedirects,
            IgnoreTlsErrors = request.IgnoreTlsErrors,
            IntervalSeconds = request.IntervalSeconds,
            RetryIntervalSeconds = request.RetryIntervalSeconds,
            TimeoutSeconds = request.TimeoutSeconds,
            ExpectedStatusCodes = request.ExpectedStatusCodes.Trim(),
            LatencyThresholdMs = request.LatencyThresholdMs,
            FailureThreshold = request.FailureThreshold,
            SuccessThreshold = request.SuccessThreshold,
            DegradedThreshold = request.DegradedThreshold,
            IsPaused = false,
            IsPublic = request.IsPublic,
            IsDeleted = false,
            CreatedAt = now,
            UpdatedAt = now,
            Runtime = new MonitorRuntime
            {
                MonitorEndpointId = endpointId,
                State = MonitorState.Unknown,
                UpdatedAt = now,
            },
        };

        dbContext.MonitorEndpoints.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        scheduleNotifier.NotifyEndpointsChanged();
        if (entity.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            sslCheckTrigger.RequestCheck(entity.Id);
        }

        return new OperationResult<MonitorEndpointDetailDto>(OperationStatus.Success, MapDetail(entity));
    }

    public async Task<OperationResult<MonitorEndpointDetailDto>> UpdateAsync(
        Guid id,
        UpsertMonitorEndpointRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = MonitorEndpointValidator.Validate(request);
        if (validationError is not null)
        {
            return new OperationResult<MonitorEndpointDetailDto>(OperationStatus.ValidationError, ErrorMessage: validationError);
        }

        var entity = await dbContext.MonitorEndpoints
            .Include(e => e.Runtime)
            .SingleOrDefaultAsync(e => e.Id == id && !e.IsDeleted, cancellationToken);

        if (entity is null)
        {
            return new OperationResult<MonitorEndpointDetailDto>(OperationStatus.NotFound, ErrorMessage: "Endpoint not found.");
        }

        if (request.ExpectedVersion.HasValue)
        {
            dbContext.Entry(entity).Property(e => e.Version).OriginalValue = request.ExpectedVersion.Value;
        }

        var now = timeProvider.GetUtcNow();
        ApplyUpdateFields(entity, request, now);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new OperationResult<MonitorEndpointDetailDto>(
                OperationStatus.ConcurrencyConflict,
                ErrorMessage: "Endpoint was modified by another request. Please refresh and try again.");
        }

        scheduleNotifier.NotifyEndpointsChanged();
        if (entity.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            sslCheckTrigger.RequestCheck(entity.Id);
        }

        return new OperationResult<MonitorEndpointDetailDto>(OperationStatus.Success, MapDetail(entity));
    }

    private void ApplyUpdateFields(MonitorEndpoint entity, UpsertMonitorEndpointRequest request, DateTimeOffset now)
    {
        var trimmedUrl = request.Url.Trim();
        var trimmedStatusCodes = request.ExpectedStatusCodes.Trim();
        var shouldResetCounters = !string.Equals(entity.Url, trimmedUrl, StringComparison.Ordinal)
            || !string.Equals(entity.ExpectedStatusCodes, trimmedStatusCodes, StringComparison.Ordinal)
            || entity.LatencyThresholdMs != request.LatencyThresholdMs;

        entity.Name = request.Name.Trim();
        entity.Url = trimmedUrl;
        entity.Method = request.Method.Trim().ToUpperInvariant();
        entity.EncryptedHeaders = EncryptHeaders(request.CustomHeaders);
        entity.RequestBody = request.RequestBody;
        entity.FollowRedirects = request.FollowRedirects;
        entity.IgnoreTlsErrors = request.IgnoreTlsErrors;
        entity.IntervalSeconds = request.IntervalSeconds;
        entity.RetryIntervalSeconds = request.RetryIntervalSeconds;
        entity.TimeoutSeconds = request.TimeoutSeconds;
        entity.ExpectedStatusCodes = trimmedStatusCodes;
        entity.LatencyThresholdMs = request.LatencyThresholdMs;
        entity.FailureThreshold = request.FailureThreshold;
        entity.SuccessThreshold = request.SuccessThreshold;
        entity.DegradedThreshold = request.DegradedThreshold;
        entity.IsPublic = request.IsPublic;
        entity.UpdatedAt = now;

        if (shouldResetCounters && entity.Runtime is not null)
        {
            entity.Runtime.ConsecutiveFailures = 0;
            entity.Runtime.ConsecutiveSuccesses = 0;
            entity.Runtime.ConsecutiveSlowChecks = 0;
            entity.Runtime.UpdatedAt = now;
        }
    }

    public async Task<OperationResult<bool>> SetPausedAsync(Guid id, bool isPaused, CancellationToken cancellationToken)
    {
        var entity = await dbContext.MonitorEndpoints
            .Include(e => e.Runtime)
            .SingleOrDefaultAsync(e => e.Id == id && !e.IsDeleted, cancellationToken);

        if (entity is null)
        {
            return new OperationResult<bool>(OperationStatus.NotFound, ErrorMessage: "Endpoint not found.");
        }

        var now = timeProvider.GetUtcNow();
        entity.IsPaused = isPaused;
        entity.UpdatedAt = now;

        if (entity.Runtime is not null)
        {
            entity.Runtime.State = isPaused ? MonitorState.Paused : MonitorState.Unknown;
            entity.Runtime.ConsecutiveFailures = 0;
            entity.Runtime.ConsecutiveSuccesses = 0;
            entity.Runtime.ConsecutiveSlowChecks = 0;
            entity.Runtime.UpdatedAt = now;
        }

        if (isPaused)
        {
            var openIncident = await dbContext.Incidents
                .SingleOrDefaultAsync(i => i.MonitorEndpointId == id && i.ResolvedAt == null, cancellationToken);
            if (openIncident is not null)
            {
                openIncident.ResolvedAt = now;
                openIncident.Cause = "Paused by operator";
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        scheduleNotifier.NotifyEndpointsChanged();
        return new OperationResult<bool>(OperationStatus.Success, isPaused);
    }

    public async Task<OperationResult<bool>> SoftDeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var entity = await dbContext.MonitorEndpoints
            .Include(e => e.Runtime)
            .SingleOrDefaultAsync(e => e.Id == id && !e.IsDeleted, cancellationToken);

        if (entity is null)
        {
            return new OperationResult<bool>(OperationStatus.NotFound, ErrorMessage: "Endpoint not found.");
        }

        var now = timeProvider.GetUtcNow();
        entity.IsDeleted = true;
        entity.DeletedAt = now;
        entity.IsPaused = true;
        entity.UpdatedAt = now;

        if (entity.Runtime is not null)
        {
            entity.Runtime.State = MonitorState.Paused;
            entity.Runtime.UpdatedAt = now;
        }

        var openIncident = await dbContext.Incidents
            .SingleOrDefaultAsync(i => i.MonitorEndpointId == id && i.ResolvedAt == null, cancellationToken);
        if (openIncident is not null)
        {
            openIncident.ResolvedAt = now;
            openIncident.Cause = "Endpoint deleted by operator";
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        scheduleNotifier.NotifyEndpointsChanged();
        return new OperationResult<bool>(OperationStatus.Success, true);
    }

    private string? EncryptHeaders(IReadOnlyDictionary<string, string>? headers)
    {
        if (headers is null || headers.Count == 0)
        {
            return null;
        }

        var json = JsonSerializer.Serialize(headers);
        return secretProtector.Protect(json);
    }

    private Dictionary<string, string>? DecryptHeaders(string? encryptedHeaders)
    {
        if (string.IsNullOrWhiteSpace(encryptedHeaders))
        {
            return null;
        }

        var json = secretProtector.Unprotect(encryptedHeaders);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(json);
    }

    private MonitorEndpointDetailDto MapDetail(MonitorEndpoint entity) => new(
        entity.Id,
        entity.Name,
        entity.Url,
        entity.Type,
        entity.Method,
        DecryptHeaders(entity.EncryptedHeaders),
        entity.RequestBody,
        entity.FollowRedirects,
        entity.IgnoreTlsErrors,
        entity.IntervalSeconds,
        entity.RetryIntervalSeconds,
        entity.TimeoutSeconds,
        entity.ExpectedStatusCodes,
        entity.LatencyThresholdMs,
        entity.FailureThreshold,
        entity.SuccessThreshold,
        entity.DegradedThreshold,
        entity.IsPaused,
        entity.IsPublic,
        entity.Runtime?.State ?? MonitorState.Unknown,
        entity.Version);
}
