using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using TaskFlow.Application.Interfaces.Security;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.Infrastructure.Tests.Security;

public class PasswordHasherServiceTests
{
    private const string ValidPassword = "Güçlü-Parola-123!";

    private readonly IdentityPasswordHasherService _service = new();

    private static string HashWithLegacyHasher(
        string password,
        PasswordHasherCompatibilityMode mode,
        int iterationCount = 10_000)
    {
        var hasher = new PasswordHasher<object>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = mode,
            IterationCount = iterationCount
        }));
        return hasher.HashPassword(new object(), password);
    }

    // Hashing

    [Fact]
    public void HashPassword_ProducesIdentityV3HashWithConfiguredIterations()
    {
        // Act
        var hash = _service.HashPassword(ValidPassword);
        var bytes = Convert.FromBase64String(hash);

        // Assert
        Assert.NotEqual(ValidPassword, hash);
        Assert.Equal(0x01, bytes[0]); // IdentityV3 biçim işareti
        var iterations = (bytes[5] << 24) | (bytes[6] << 16) | (bytes[7] << 8) | bytes[8];
        Assert.Equal(IdentityPasswordHasherService.IterationCount, iterations);
        Assert.Equal(220_000, iterations);
    }

    [Fact]
    public void HashPassword_SamePasswordTwice_ProducesDifferentHashes()
    {
        // Act
        var first = _service.HashPassword(ValidPassword);
        var second = _service.HashPassword(ValidPassword);

        // Assert
        Assert.NotEqual(first, second);
        Assert.Equal(PasswordVerificationStatus.Success, _service.VerifyPassword(first, ValidPassword));
        Assert.Equal(PasswordVerificationStatus.Success, _service.VerifyPassword(second, ValidPassword));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void HashPassword_WithEmptyPassword_ThrowsArgumentException(string? password)
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(() => _service.HashPassword(password!));

        // Assert
        Assert.Equal("password", exception.ParamName);
    }

    // Verification

    [Fact]
    public void VerifyPassword_WithCorrectPassword_ReturnsSuccess()
    {
        // Arrange
        var hash = _service.HashPassword(ValidPassword);

        // Act
        var result = _service.VerifyPassword(hash, ValidPassword);

        // Assert
        Assert.Equal(PasswordVerificationStatus.Success, result);
    }

    [Theory]
    [InlineData("Güçlü-Parola-124!")]
    [InlineData("güçlü-parola-123!")]
    [InlineData("Güçlü-Parola-123")]
    public void VerifyPassword_WithWrongPassword_ReturnsFailed(string wrongPassword)
    {
        // Arrange
        var hash = _service.HashPassword(ValidPassword);

        // Act
        var result = _service.VerifyPassword(hash, wrongPassword);

        // Assert
        Assert.Equal(PasswordVerificationStatus.Failed, result);
    }

    [Theory]
    [InlineData("bu-base64-degil!!")]
    [InlineData("AQ==")]
    [InlineData("AAAAAAAAAAAAAAAA")]
    [InlineData("/////////////////////w==")]
    public void VerifyPassword_WithMalformedHash_ReturnsFailed(string malformedHash)
    {
        // Act
        var result = _service.VerifyPassword(malformedHash, ValidPassword);

        // Assert
        Assert.Equal(PasswordVerificationStatus.Failed, result);
    }

    [Fact]
    public void VerifyPassword_WithTruncatedHash_ReturnsFailed()
    {
        // Arrange
        var hash = _service.HashPassword(ValidPassword);
        var bytes = Convert.FromBase64String(hash);
        var truncated = Convert.ToBase64String(bytes[..20]);

        // Act
        var result = _service.VerifyPassword(truncated, ValidPassword);

        // Assert
        Assert.Equal(PasswordVerificationStatus.Failed, result);
    }

    [Fact]
    public void VerifyPassword_WithTamperedHash_ReturnsFailed()
    {
        // Arrange
        var bytes = Convert.FromBase64String(_service.HashPassword(ValidPassword));
        bytes[^1] ^= 0xFF;
        var tampered = Convert.ToBase64String(bytes);

        // Act
        var result = _service.VerifyPassword(tampered, ValidPassword);

        // Assert
        Assert.Equal(PasswordVerificationStatus.Failed, result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void VerifyPassword_WithEmptyHash_ReturnsFailed(string? passwordHash)
    {
        // Act
        var result = _service.VerifyPassword(passwordHash!, ValidPassword);

        // Assert
        Assert.Equal(PasswordVerificationStatus.Failed, result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void VerifyPassword_WithEmptyPassword_ReturnsFailed(string? password)
    {
        // Arrange
        var hash = _service.HashPassword(ValidPassword);

        // Act
        var result = _service.VerifyPassword(hash, password!);

        // Assert
        Assert.Equal(PasswordVerificationStatus.Failed, result);
    }

    // Unicode and whitespace

    [Theory]
    [InlineData("İstanbul-ğüşöçı-ĞÜŞÖÇ")]
    [InlineData("密码-パスワード-пароль")]
    [InlineData("emoji-🔐🚀-parola")]
    public void HashAndVerify_WithUnicodePassword_Succeeds(string password)
    {
        // Arrange
        var hash = _service.HashPassword(password);

        // Act
        var result = _service.VerifyPassword(hash, password);

        // Assert
        Assert.Equal(PasswordVerificationStatus.Success, result);
    }

    [Fact]
    public void VerifyPassword_WithDifferentUnicodeCasing_ReturnsFailed()
    {
        // Arrange
        var hash = _service.HashPassword("İstanbul");

        // Act
        var result = _service.VerifyPassword(hash, "istanbul");

        // Assert
        Assert.Equal(PasswordVerificationStatus.Failed, result);
    }

    [Fact]
    public void HashAndVerify_WithSurroundingWhitespace_PreservesWhitespace()
    {
        // Arrange
        const string password = "  boşluklu parola  ";
        var hash = _service.HashPassword(password);

        // Act
        var exact = _service.VerifyPassword(hash, password);
        var trimmed = _service.VerifyPassword(hash, password.Trim());

        // Assert
        Assert.Equal(PasswordVerificationStatus.Success, exact);
        Assert.Equal(PasswordVerificationStatus.Failed, trimmed);
    }

    // Rehash

    [Fact]
    public void VerifyPassword_WithLowerIterationV3Hash_ReturnsSuccessRehashNeeded()
    {
        // Arrange
        var legacyHash = HashWithLegacyHasher(ValidPassword, PasswordHasherCompatibilityMode.IdentityV3, 100_000);

        // Act
        var result = _service.VerifyPassword(legacyHash, ValidPassword);

        // Assert
        Assert.Equal(PasswordVerificationStatus.SuccessRehashNeeded, result);
    }

    [Fact]
    public void VerifyPassword_WithLowerIterationV3HashAndWrongPassword_ReturnsFailed()
    {
        // Arrange
        var legacyHash = HashWithLegacyHasher(ValidPassword, PasswordHasherCompatibilityMode.IdentityV3, 100_000);

        // Act
        var result = _service.VerifyPassword(legacyHash, "yanlış");

        // Assert
        Assert.Equal(PasswordVerificationStatus.Failed, result);
    }

    [Fact]
    public void VerifyPassword_WithIdentityV2Hash_ReturnsSuccessRehashNeeded()
    {
        // Arrange
        var legacyHash = HashWithLegacyHasher(ValidPassword, PasswordHasherCompatibilityMode.IdentityV2);

        // Act
        var result = _service.VerifyPassword(legacyHash, ValidPassword);

        // Assert
        Assert.Equal(PasswordVerificationStatus.SuccessRehashNeeded, result);
    }
}
