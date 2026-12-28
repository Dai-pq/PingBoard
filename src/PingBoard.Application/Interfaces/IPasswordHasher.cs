using PingBoard.Domain.Entities;

namespace PingBoard.Application.Interfaces;

public enum PasswordVerifyResult
{
    Failed = 0,
    Success = 1,
    SuccessRehashNeeded = 2,
}

public interface IPasswordHasher
{
    string Hash(User user, string password);

    PasswordVerifyResult Verify(User user, string passwordHash, string providedPassword);
}
