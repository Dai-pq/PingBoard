namespace PingBoard.Domain.Enums;

public enum NotificationType
{
    Down = 0,
    Up = 1,
    Degraded = 2,
    Recovered = 3,
    SslExpiring = 4,
    SslInvalid = 5,
    Test = 6,
}
