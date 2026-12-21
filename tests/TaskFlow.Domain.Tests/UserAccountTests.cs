using TaskFlow.Domain.Entities;

namespace TaskFlow.Domain.Tests;

public class UserAccountTests
{
    private const string ValidHash = "hashed-password-value";

    private static UserAccount CreateUser() => new("Zeynep", "zeynep@example.com", ValidHash);

    [Fact]
    public void Constructor_WithValidArguments_CreatesUserAccount()
    {
        // Arrange
        var before = DateTime.UtcNow;

        // Act
        var user = new UserAccount("Zeynep", "zeynep@example.com", ValidHash);
        var after = DateTime.UtcNow;

        // Assert
        Assert.NotEqual(Guid.Empty, user.Id);
        Assert.Equal("Zeynep", user.DisplayName);
        Assert.Equal("zeynep@example.com", user.Email);
        Assert.Equal(ValidHash, user.PasswordHash);
        Assert.InRange(user.CreatedAtUtc, before, after);
        Assert.Equal(DateTimeKind.Utc, user.CreatedAtUtc.Kind);
        Assert.Equal(user.CreatedAtUtc, user.UpdatedAtUtc);
    }

    [Fact]
    public void Constructor_TrimsDisplayName()
    {
        // Act
        var user = new UserAccount("  Zeynep  ", "zeynep@example.com", ValidHash);

        // Assert
        Assert.Equal("Zeynep", user.DisplayName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithEmptyDisplayName_ThrowsArgumentException(string displayName)
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(
            () => new UserAccount(displayName, "zeynep@example.com", ValidHash));

        // Assert
        Assert.Equal("displayName", exception.ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithEmptyEmail_ThrowsArgumentException(string email)
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(() => new UserAccount("Zeynep", email, ValidHash));

        // Assert
        Assert.Equal("email", exception.ParamName);
    }

    [Theory]
    [InlineData("zeynep")]
    [InlineData("zeynep@")]
    [InlineData("@example.com")]
    [InlineData("zeynep@@example.com")]
    [InlineData("zeynep example@example.com")]
    [InlineData("Zeynep <zeynep@example.com>")]
    public void Constructor_WithInvalidEmailFormat_ThrowsArgumentException(string email)
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(() => new UserAccount("Zeynep", email, ValidHash));

        // Assert
        Assert.Equal("email", exception.ParamName);
    }

    [Theory]
    [InlineData("  Zeynep@Example.COM  ", "zeynep@example.com")]
    [InlineData("ZEYNEP.YILMAZ@EXAMPLE.COM", "zeynep.yilmaz@example.com")]
    public void Constructor_NormalizesEmailWithTrimAndLowerInvariant(string email, string expected)
    {
        // Act
        var user = new UserAccount("Zeynep", email, ValidHash);

        // Assert
        Assert.Equal(expected, user.Email);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithEmptyPasswordHash_ThrowsArgumentException(string passwordHash)
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(
            () => new UserAccount("Zeynep", "zeynep@example.com", passwordHash));

        // Assert
        Assert.Equal("passwordHash", exception.ParamName);
    }

    [Fact]
    public void Constructor_KeepsPasswordHashUnchanged()
    {
        // Arrange
        const string hash = " $2a$11$AbC/xyz= ";

        // Act
        var user = new UserAccount("Zeynep", "zeynep@example.com", hash);

        // Assert
        Assert.Equal(hash, user.PasswordHash);
    }

    [Fact]
    public void ChangeDisplayName_WithNewName_UpdatesNameAndTimestamp()
    {
        // Arrange
        var user = CreateUser();
        var before = DateTime.UtcNow;

        // Act
        user.ChangeDisplayName("  Zeynep Yılmaz ");
        var after = DateTime.UtcNow;

        // Assert
        Assert.Equal("Zeynep Yılmaz", user.DisplayName);
        Assert.InRange(user.UpdatedAtUtc, before, after);
    }

    [Fact]
    public void ChangeDisplayName_WithEmptyName_ThrowsAndKeepsName()
    {
        // Arrange
        var user = CreateUser();

        // Act
        Assert.Throws<ArgumentException>(() => user.ChangeDisplayName("  "));

        // Assert
        Assert.Equal("Zeynep", user.DisplayName);
    }

    [Fact]
    public void ChangeDisplayName_WithSameName_DoesNotChangeUpdatedAtUtc()
    {
        // Arrange
        var user = CreateUser();
        var updatedAt = user.UpdatedAtUtc;

        // Act
        user.ChangeDisplayName(" Zeynep ");

        // Assert
        Assert.Equal(updatedAt, user.UpdatedAtUtc);
    }

    [Fact]
    public void ChangePasswordHash_WithNewHash_UpdatesHashAndTimestamp()
    {
        // Arrange
        var user = CreateUser();
        var before = DateTime.UtcNow;

        // Act
        user.ChangePasswordHash("new-hashed-password-value");
        var after = DateTime.UtcNow;

        // Assert
        Assert.Equal("new-hashed-password-value", user.PasswordHash);
        Assert.InRange(user.UpdatedAtUtc, before, after);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ChangePasswordHash_WithEmptyHash_ThrowsAndKeepsHash(string passwordHash)
    {
        // Arrange
        var user = CreateUser();

        // Act
        var exception = Assert.Throws<ArgumentException>(() => user.ChangePasswordHash(passwordHash));

        // Assert
        Assert.Equal("passwordHash", exception.ParamName);
        Assert.Equal(ValidHash, user.PasswordHash);
    }

    [Fact]
    public void ChangePasswordHash_WithSameHash_DoesNotChangeUpdatedAtUtc()
    {
        // Arrange
        var user = CreateUser();
        var updatedAt = user.UpdatedAtUtc;

        // Act
        user.ChangePasswordHash(ValidHash);

        // Assert
        Assert.Equal(updatedAt, user.UpdatedAtUtc);
    }
}
