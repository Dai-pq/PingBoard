using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using PingBoard.Application.Interfaces;

namespace PingBoard.Infrastructure.Security;

/// <summary>
/// Encrypts sensitive DB secrets (AlertChannel config, MonitorEndpoint headers) using AES-256-GCM
/// with versioned ciphertext format <c>v1:&lt;nonce&gt;:&lt;tag&gt;:&lt;cipher&gt;</c> for future key rotation.
/// </summary>
public sealed class AesGcmSecretProtector : ISecretProtector
{
    private const string CurrentVersion = "v1";
    private const int KeySizeBytes = 32;
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;

    private readonly byte[] _key;

    public AesGcmSecretProtector(IOptions<EncryptionOptions> options)
        : this(options.Value.Key)
    {
    }

    public AesGcmSecretProtector(string base64Key)
    {
        if (string.IsNullOrWhiteSpace(base64Key))
        {
            throw new InvalidOperationException(
                $"{EncryptionOptions.EnvVarName} is required (generate with: openssl rand -base64 32).");
        }

        byte[] decoded;
        try
        {
            decoded = Convert.FromBase64String(base64Key.Trim());
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException(
                $"{EncryptionOptions.EnvVarName} must be a valid base64-encoded 32-byte key.", ex);
        }

        if (decoded.Length != KeySizeBytes)
        {
            throw new InvalidOperationException(
                $"{EncryptionOptions.EnvVarName} must decode to exactly {KeySizeBytes} bytes (got {decoded.Length}).");
        }

        _key = decoded;
    }

    public string Protect(string plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);

        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var nonce = new byte[NonceSizeBytes];
        RandomNumberGenerator.Fill(nonce);

        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[TagSizeBytes];

        using var aes = new AesGcm(_key, TagSizeBytes);
        aes.Encrypt(nonce, plaintextBytes, ciphertext, tag);

        return string.Create(
            null,
            $"{CurrentVersion}:{Convert.ToBase64String(nonce)}:{Convert.ToBase64String(tag)}:{Convert.ToBase64String(ciphertext)}");
    }

    public string Unprotect(string ciphertext)
    {
        if (string.IsNullOrWhiteSpace(ciphertext))
        {
            throw new CryptographicException("Ciphertext cannot be empty.");
        }

        var parts = ciphertext.Split(':');
        if (parts.Length != 4 || !string.Equals(parts[0], CurrentVersion, StringComparison.Ordinal))
        {
            throw new CryptographicException("Unsupported or malformed ciphertext format.");
        }

        byte[] nonce;
        byte[] tag;
        byte[] encryptedBytes;
        try
        {
            nonce = Convert.FromBase64String(parts[1]);
            tag = Convert.FromBase64String(parts[2]);
            encryptedBytes = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("Malformed base64 payload in ciphertext.", ex);
        }

        if (nonce.Length != NonceSizeBytes || tag.Length != TagSizeBytes)
        {
            throw new CryptographicException("Invalid AES-GCM nonce or authentication tag size.");
        }

        var plaintextBytes = new byte[encryptedBytes.Length];
        using var aes = new AesGcm(_key, TagSizeBytes);
        aes.Decrypt(nonce, encryptedBytes, tag, plaintextBytes);

        return Encoding.UTF8.GetString(plaintextBytes);
    }
}
