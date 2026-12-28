namespace PingBoard.Infrastructure.Monitoring;

public sealed class CanaryOptions
{
    public const string EnabledEnvVar = "PINGBOARD_CANARY_ENABLED";
    public const string TargetsEnvVar = "PINGBOARD_CANARY_TARGETS";

    public bool Enabled { get; set; } = true;

    public string Targets { get; set; } = "1.1.1.1:443,8.8.8.8:53";

    public int WindowSeconds { get; set; } = 60;

    public int MinActiveEndpoints { get; set; } = 10;

    public double FailureRatioThreshold { get; set; } = 0.50;

    public int ProbeTimeoutSeconds { get; set; } = 3;

    public int ProbeCooldownSeconds { get; set; } = 10;
}
