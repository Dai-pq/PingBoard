namespace PingBoard.Infrastructure.Security;

public sealed class EncryptionOptions
{
    public const string EnvVarName = "PINGBOARD_ENCRYPTION_KEY";

    public string Key { get; set; } = string.Empty;
}
