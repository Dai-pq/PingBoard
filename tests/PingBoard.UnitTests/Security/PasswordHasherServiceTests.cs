using AwesomeAssertions;
using PingBoard.Application.Interfaces;
using PingBoard.Domain.Entities;
using PingBoard.Infrastructure.Security;
using Xunit;

namespace PingBoard.UnitTests.Security;

public sealed class PasswordHasherServiceTests
{
    private readonly PasswordHasherService _sut = new();
    private readonly User _user = new() { Id = Guid.NewGuid(), Email = "admin@example.com" };

    [Fact]
    public void HashAndVerify_WithMatchingPassword_ReturnsSuccess()
    {
        var hash = _sut.Hash(_user, "StrongPassword123!");

        hash.Should().StartWith("v1:");
        hash.Should().NotContain("StrongPassword123!");
        _sut.Verify(_user, hash, "StrongPassword123!").Should().Be(PasswordVerifyResult.Success);
    }

    [Fact]
    public void Verify_WithWrongPassword_ReturnsFailed()
    {
        var hash = _sut.Hash(_user, "StrongPassword123!");

        _sut.Verify(_user, hash, "WrongPassword!").Should().Be(PasswordVerifyResult.Failed);
    }

    [Fact]
    public void Hash_SamePasswordTwice_ProducesDifferentSaltedHashes()
    {
        var hash1 = _sut.Hash(_user, "SamePassword123!");
        var hash2 = _sut.Hash(_user, "SamePassword123!");

        hash1.Should().NotBe(hash2);
    }

    [Theory]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("v2:210000:AAAA:BBBB")]
    public void Verify_WithMalformedHash_ReturnsFailed(string badHash)
    {
        _sut.Verify(_user, badHash, "StrongPassword123!").Should().Be(PasswordVerifyResult.Failed);
    }
}
