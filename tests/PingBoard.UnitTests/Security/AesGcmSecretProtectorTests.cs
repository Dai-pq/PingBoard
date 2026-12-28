using System.Security.Cryptography;
using AwesomeAssertions;
using PingBoard.Infrastructure.Security;
using Xunit;

namespace PingBoard.UnitTests.Security;

public sealed class AesGcmSecretProtectorTests
{
    private static readonly string ValidKey = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());

    [Fact]
    public void ProtectAndUnprotect_RoundTripsPlaintextWithVersionPrefix()
    {
        var protector = new AesGcmSecretProtector(ValidKey);
        const string secret = """{"botToken":"123456:ABC-DEF","chatId":"-100999"}""";

        var protectedValue = protector.Protect(secret);

        protectedValue.Should().StartWith("v1:");
        protectedValue.Should().NotContain("123456:ABC-DEF");
        protector.Unprotect(protectedValue).Should().Be(secret);
    }

    [Fact]
    public void Protect_UsesUniqueRandomNonceEachTime()
    {
        var protector = new AesGcmSecretProtector(ValidKey);

        var first = protector.Protect("same-secret");
        var second = protector.Protect("same-secret");

        first.Should().NotBe(second);
        protector.Unprotect(first).Should().Be("same-secret");
        protector.Unprotect(second).Should().Be("same-secret");
    }

    [Fact]
    public void Unprotect_WhenTampered_ThrowsCryptographicException()
    {
        var protector = new AesGcmSecretProtector(ValidKey);
        var parts = protector.Protect("top-secret").Split(':');
        var rawCipher = Convert.FromBase64String(parts[3]);
        rawCipher[0] ^= 0xFF;
        var tampered = $"{parts[0]}:{parts[1]}:{parts[2]}:{Convert.ToBase64String(rawCipher)}";

        var act = () => protector.Unprotect(tampered);

        act.Should().Throw<CryptographicException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-base64!!!")]
    [InlineData("AAAA")]
    public void Constructor_WithInvalidKey_ThrowsInvalidOperationException(string badKey)
    {
        var act = () => new AesGcmSecretProtector(badKey);

        act.Should().Throw<InvalidOperationException>();
    }
}
