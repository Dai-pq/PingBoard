using System.Globalization;
using System.Runtime.InteropServices;

namespace PingBoard.Domain.Services;

[StructLayout(LayoutKind.Auto)]
public readonly record struct StatusCodeRange(int Min, int Max)
{
    public bool Contains(int statusCode) => statusCode >= Min && statusCode <= Max;
}

/// <summary>
/// Parses and matches HTTP status code rules like <c>"200-399"</c> or <c>"200-299,301,302"</c>.
/// </summary>
public static class ExpectedStatusCodeParser
{
    public static bool TryParse(string? expression, out IReadOnlyList<StatusCodeRange> ranges)
    {
        ranges = [];
        if (string.IsNullOrWhiteSpace(expression))
        {
            return false;
        }

        var result = new List<StatusCodeRange>();
        var segments = expression.Split(',', StringSplitOptions.TrimEntries);
        foreach (var segment in segments)
        {
            if (string.IsNullOrEmpty(segment))
            {
                return false;
            }

            var dashIndex = segment.IndexOf('-', StringComparison.Ordinal);
            if (dashIndex < 0)
            {
                if (!TryParseCode(segment, out var single))
                {
                    return false;
                }

                result.Add(new StatusCodeRange(single, single));
                continue;
            }

            var left = segment[..dashIndex].Trim();
            var right = segment[(dashIndex + 1)..].Trim();
            if (!TryParseCode(left, out var min) || !TryParseCode(right, out var max) || min > max)
            {
                return false;
            }

            result.Add(new StatusCodeRange(min, max));
        }

        if (result.Count == 0)
        {
            return false;
        }

        ranges = result;
        return true;
    }

    public static bool IsMatch(string? expression, int statusCode)
    {
        if (!TryParse(expression, out var ranges))
        {
            return false;
        }

        foreach (var range in ranges)
        {
            if (range.Contains(statusCode))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryParseCode(string token, out int code)
        => int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out code)
           && code >= 100
           && code <= 599;
}
