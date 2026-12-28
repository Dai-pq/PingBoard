using System.Globalization;
using System.Security.Cryptography;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;

namespace PingBoard.Infrastructure.Security;

/// <summary>
/// OWASP-aligned PBKDF2-HMAC-SHA512 password hasher with versioned format <c>v1:&lt;iterations&gt;:&lt;salt&gt;:&lt;hash&gt;</c>.
/// </summary>
public sealed class PasswordHasherService : IPasswordHasher
{
    private const string CurrentVersion = "v1";
    private const int CurrentIterations = 210_000;
    private const int SaltSizeBytes = 16;
    private const int HashSizeBytes = 32;

    public string Hash(User user, string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);

        var salt = new byte[SaltSizeBytes];
        RandomNumberGenerator.Fill(salt);

        var hash = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            CurrentIterations,
            HashAlgorithmName.SHA512,
            HashSizeBytes);

        return string.Format(
            CultureInfo.InvariantCulture,
            "{0}:{1}:{2}:{3}",
            CurrentVersion,
            CurrentIterations,
            Convert.ToBase64String(salt),
            Convert.ToBase64String(hash));
    }

    public PasswordVerifyResult Verify(User user, string passwordHash, string providedPassword)
    {
        if (string.IsNullOrWhiteSpace(passwordHash) || string.IsNullOrEmpty(providedPassword))
        {
            return PasswordVerifyResult.Failed;
        }

        var parts = passwordHash.Split(':');
        if (parts.Length != 4
            || !string.Equals(parts[0], CurrentVersion, StringComparison.Ordinal)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations)
            || iterations < 10_000)
        {
            return PasswordVerifyResult.Failed;
        }

        byte[] salt;
        byte[] expectedHash;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expectedHash = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return PasswordVerifyResult.Failed;
        }

        if (salt.Length != SaltSizeBytes || expectedHash.Length != HashSizeBytes)
        {
            return PasswordVerifyResult.Failed;
        }

        var actualHash = Rfc2898DeriveBytes.Pbkdf2(
            providedPassword,
            salt,
            iterations,
            HashAlgorithmName.SHA512,
            HashSizeBytes);

        if (!CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
        {
            return PasswordVerifyResult.Failed;
        }

        return iterations < CurrentIterations
            ? PasswordVerifyResult.SuccessRehashNeeded
            : PasswordVerifyResult.Success;
    }
}
