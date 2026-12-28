using PingBoard.Domain.Services;

namespace PingBoard.Application.Features.Endpoints;

public static class MonitorEndpointValidator
{
    private static readonly HashSet<string> AllowedMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "GET",
        "HEAD",
        "POST",
    };

    public static string? Validate(UpsertMonitorEndpointRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 200)
        {
            return "Name is required and must be 200 characters or fewer.";
        }

        if (string.IsNullOrWhiteSpace(request.Url) || request.Url.Trim().Length > 2048
            || !Uri.TryCreate(request.Url.Trim(), UriKind.Absolute, out var uri)
            || (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            return "Url must be a valid absolute http:// or https:// URL.";
        }

        if (string.IsNullOrWhiteSpace(request.Method) || !AllowedMethods.Contains(request.Method.Trim()))
        {
            return "Method must be GET, HEAD, or POST.";
        }

        if (request.IntervalSeconds is < 30 or > 3600)
        {
            return "IntervalSeconds must be between 30 and 3600.";
        }

        if (request.TimeoutSeconds is < 1 or > 30)
        {
            return "TimeoutSeconds must be between 1 and 30.";
        }

        if (request.TimeoutSeconds >= request.IntervalSeconds)
        {
            return "TimeoutSeconds must be strictly less than IntervalSeconds.";
        }

        if (request.RetryIntervalSeconds is < 5 or > 300)
        {
            return "RetryIntervalSeconds must be between 5 and 300.";
        }

        if (request.FailureThreshold is < 1 or > 20
            || request.SuccessThreshold is < 1 or > 10
            || request.DegradedThreshold is < 1 or > 20)
        {
            return "Thresholds are out of allowed range.";
        }

        if (request.LatencyThresholdMs is < 50 or > 60_000)
        {
            return "LatencyThresholdMs must be between 50 and 60000 ms.";
        }

        if (!ExpectedStatusCodeParser.TryParse(request.ExpectedStatusCodes, out _))
        {
            return "ExpectedStatusCodes must be valid status codes or ranges (e.g. 200-299,301).";
        }

        return null;
    }
}
