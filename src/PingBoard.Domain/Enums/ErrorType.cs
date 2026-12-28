namespace PingBoard.Domain.Enums;

public enum ErrorType
{
    None = 0,
    Dns = 1,
    Timeout = 2,
    ConnectionRefused = 3,
    Tls = 4,
    StatusMismatch = 5,
    SsrfBlocked = 6,
    Unknown = 7,
}
