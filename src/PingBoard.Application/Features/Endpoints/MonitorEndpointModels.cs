using PingBoard.Domain.Enums;

namespace PingBoard.Application.Features.Endpoints;

public enum OperationStatus
{
    Success = 0,
    ValidationError = 1,
    NotFound = 2,
    ConcurrencyConflict = 3,
}

public sealed record OperationResult<T>(OperationStatus Status, T? Value = default, string? ErrorMessage = null)
{
    public bool IsSuccess => Status == OperationStatus.Success;
}

public sealed record MonitorEndpointSummaryDto(
    Guid Id,
    string Name,
    string Url,
    MonitorType Type,
    string Method,
    int IntervalSeconds,
    int TimeoutSeconds,
    string ExpectedStatusCodes,
    int? LatencyThresholdMs,
    bool IsPaused,
    bool IsPublic,
    MonitorState State,
    int? LastLatencyMs,
    DateTimeOffset? LastCheckedAt,
    uint Version);

public sealed record MonitorEndpointDetailDto(
    Guid Id,
    string Name,
    string Url,
    MonitorType Type,
    string Method,
    IReadOnlyDictionary<string, string>? CustomHeaders,
    string? RequestBody,
    bool FollowRedirects,
    bool IgnoreTlsErrors,
    int IntervalSeconds,
    int RetryIntervalSeconds,
    int TimeoutSeconds,
    string ExpectedStatusCodes,
    int? LatencyThresholdMs,
    int FailureThreshold,
    int SuccessThreshold,
    int DegradedThreshold,
    bool IsPaused,
    bool IsPublic,
    MonitorState State,
    uint Version);

public sealed record UpsertMonitorEndpointRequest(
    string Name,
    string Url,
    string Method = "GET",
    IReadOnlyDictionary<string, string>? CustomHeaders = null,
    string? RequestBody = null,
    bool FollowRedirects = true,
    bool IgnoreTlsErrors = false,
    int IntervalSeconds = 60,
    int RetryIntervalSeconds = 15,
    int TimeoutSeconds = 10,
    string ExpectedStatusCodes = "200-399",
    int? LatencyThresholdMs = null,
    int FailureThreshold = 3,
    int SuccessThreshold = 2,
    int DegradedThreshold = 3,
    bool IsPublic = false,
    uint? ExpectedVersion = null);

public interface IMonitorEndpointService
{
    Task<IReadOnlyList<MonitorEndpointSummaryDto>> ListAsync(CancellationToken cancellationToken);

    Task<MonitorEndpointDetailDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<OperationResult<MonitorEndpointDetailDto>> CreateAsync(UpsertMonitorEndpointRequest request, CancellationToken cancellationToken);

    Task<OperationResult<MonitorEndpointDetailDto>> UpdateAsync(Guid id, UpsertMonitorEndpointRequest request, CancellationToken cancellationToken);

    Task<OperationResult<bool>> SetPausedAsync(Guid id, bool isPaused, CancellationToken cancellationToken);

    Task<OperationResult<bool>> SoftDeleteAsync(Guid id, CancellationToken cancellationToken);
}
