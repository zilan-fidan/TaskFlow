using TaskFlow.Domain.Common;

namespace TaskFlow.Domain.Tests;

public class EmailAddressRulesTests
{
    [Theory]
    [InlineData("  Ayse@Example.COM  ", "ayse@example.com")]
    [InlineData("ZEYNEP.YILMAZ@EXAMPLE.COM", "zeynep.yilmaz@example.com")]
    [InlineData("ali@example.com", "ali@example.com")]
    public void Normalize_TrimsAndLowercasesInvariant(string email, string expected)
    {
        // Act
        var normalized = EmailAddressRules.Normalize(email);

        // Assert
        Assert.Equal(expected, normalized);
    }

    [Fact]
    public void Normalize_WithNull_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => EmailAddressRules.Normalize(null!));
    }

    [Theory]
    [InlineData("ali@example.com")]
    [InlineData("zeynep.yilmaz@example.com")]
    public void IsValidNormalized_WithBareAddress_ReturnsTrue(string email)
    {
        // Act & Assert
        Assert.True(EmailAddressRules.IsValidNormalized(email));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("zeynep")]
    [InlineData("zeynep@")]
    [InlineData("@example.com")]
    [InlineData("zeynep@@example.com")]
    [InlineData("zeynep example@example.com")]
    [InlineData("zeynep <zeynep@example.com>")]
    public void IsValidNormalized_WithInvalidAddress_ReturnsFalse(string email)
    {
        // Act & Assert
        Assert.False(EmailAddressRules.IsValidNormalized(email));
    }

    [Fact]
    public void UserAccount_UsesSameNormalizationAsRules()
    {
        // Arrange
        const string input = "  Mixed.Case@Example.COM ";

        // Act
        var user = new Entities.UserAccount("Ad", input, "hash");

        // Assert
        Assert.Equal(EmailAddressRules.Normalize(input), user.Email);
    }
}
