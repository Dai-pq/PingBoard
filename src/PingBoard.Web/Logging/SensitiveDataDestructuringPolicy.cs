using System.Diagnostics.CodeAnalysis;
using PingBoard.Domain.Entities;
using Serilog.Core;
using Serilog.Events;

namespace PingBoard.Web.Logging;

/// <summary>
/// Prevents accidental leaking of secrets (AlertChannel config, passwords, headers, tokens) in structured logs.
/// </summary>
public sealed class SensitiveDataDestructuringPolicy : IDestructuringPolicy
{
    private const string Redacted = "[REDACTED]";

    private static readonly string[] SensitivePropertyFragments =
    [
        "password",
        "secret",
        "token",
        "encryptedconfig",
        "encryptedheaders",
        "authorization",
        "webhook",
        "connectionstring",
        "apikey",
    ];

    public bool TryDestructure(
        object value,
        ILogEventPropertyValueFactory propertyValueFactory,
        [NotNullWhen(true)] out LogEventPropertyValue? result)
    {
        switch (value)
        {
            case AlertChannel channel:
                result = new StructureValue(
                [
                    new LogEventProperty(nameof(channel.Id), new ScalarValue(channel.Id)),
                    new LogEventProperty(nameof(channel.Name), new ScalarValue(channel.Name)),
                    new LogEventProperty(nameof(channel.Type), new ScalarValue(channel.Type.ToString())),
                    new LogEventProperty(nameof(channel.IsEnabled), new ScalarValue(channel.IsEnabled)),
                    new LogEventProperty(nameof(channel.EncryptedConfig), new ScalarValue(Redacted)),
                ]);
                return true;

            case User user:
                result = new StructureValue(
                [
                    new LogEventProperty(nameof(user.Id), new ScalarValue(user.Id)),
                    new LogEventProperty(nameof(user.Email), new ScalarValue(user.Email)),
                    new LogEventProperty(nameof(user.PasswordHash), new ScalarValue(Redacted)),
                ]);
                return true;

            case MonitorEndpoint endpoint:
                result = new StructureValue(
                [
                    new LogEventProperty(nameof(endpoint.Id), new ScalarValue(endpoint.Id)),
                    new LogEventProperty(nameof(endpoint.Name), new ScalarValue(endpoint.Name)),
                    new LogEventProperty(nameof(endpoint.Url), new ScalarValue(endpoint.Url)),
                    new LogEventProperty(nameof(endpoint.Type), new ScalarValue(endpoint.Type.ToString())),
                    new LogEventProperty(nameof(endpoint.EncryptedHeaders), new ScalarValue(endpoint.EncryptedHeaders is null ? null : Redacted)),
                ]);
                return true;

            case IDictionary<string, string> dict:
                var safePairs = dict.Select(kvp =>
                {
                    var safeVal = IsSensitiveName(kvp.Key) ? Redacted : kvp.Value;
                    return new KeyValuePair<ScalarValue, LogEventPropertyValue>(
                        new ScalarValue(kvp.Key),
                        new ScalarValue(safeVal));
                });
                result = new DictionaryValue(safePairs);
                return true;

            default:
                result = null;
                return false;
        }
    }

    public static bool IsSensitiveName(string name)
    {
        foreach (var fragment in SensitivePropertyFragments)
        {
            if (name.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
