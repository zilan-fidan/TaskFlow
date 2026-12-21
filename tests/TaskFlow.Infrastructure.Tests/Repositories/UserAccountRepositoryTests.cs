using Microsoft.EntityFrameworkCore;
using TaskFlow.Domain.Entities;

namespace TaskFlow.Infrastructure.Tests.Repositories;

public class UserAccountRepositoryTests : SqliteDatabaseTestBase
{
    [Fact]
    public async Task AddAsync_ThenSaveChanges_PersistsUser()
    {
        // Arrange
        var user = new UserAccount("Ayşe", "ayse@example.com", "hash");

        // Act
        await using (var scope = CreateScope())
        {
            await scope.Users.AddAsync(user);
            await scope.UnitOfWork.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        var saved = await verifyContext.UserAccounts.SingleAsync();
        Assert.Equal(user.Id, saved.Id);
        Assert.Equal("ayse@example.com", saved.Email);
    }

    [Fact]
    public async Task GetByIdAsync_ExistingUser_ReturnsTrackedEntity()
    {
        // Arrange
        var user = await SeedUserAsync();
        await using var scope = CreateScope();

        // Act
        var found = await scope.Users.GetByIdAsync(user.Id);

        // Assert
        Assert.NotNull(found);
        Assert.Equal(user.Id, found.Id);
        Assert.Equal(EntityState.Unchanged, scope.Context.Entry(found).State);
    }

    [Fact]
    public async Task GetByIdAsync_UnknownId_ReturnsNull()
    {
        // Arrange
        await SeedUserAsync();
        await using var scope = CreateScope();

        // Act
        var found = await scope.Users.GetByIdAsync(Guid.CreateVersion7());

        // Assert
        Assert.Null(found);
    }

    [Fact]
    public async Task GetByEmailAsync_NormalizedEmail_ReturnsUser()
    {
        // Arrange
        var user = await SeedUserAsync("ali@example.com");
        await SeedUserAsync("veli@example.com");
        await using var scope = CreateScope();

        // Act
        var found = await scope.Users.GetByEmailAsync("ali@example.com");

        // Assert
        Assert.NotNull(found);
        Assert.Equal(user.Id, found.Id);
    }

    [Fact]
    public async Task GetByEmailAsync_UnknownEmail_ReturnsNull()
    {
        // Arrange
        await SeedUserAsync("ali@example.com");
        await using var scope = CreateScope();

        // Act
        var found = await scope.Users.GetByEmailAsync("yok@example.com");

        // Assert
        Assert.Null(found);
    }

    [Fact]
    public async Task UpdateTrackedUser_ThenSaveChanges_PersistsChanges()
    {
        // Arrange
        var user = await SeedUserAsync();

        // Act
        await using (var scope = CreateScope())
        {
            var tracked = await scope.Users.GetByIdAsync(user.Id);
            tracked!.ChangeDisplayName("Yeni Ad");
            tracked.ChangePasswordHash("new-hash");
            await scope.UnitOfWork.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        var saved = await verifyContext.UserAccounts.SingleAsync();
        Assert.Equal("Yeni Ad", saved.DisplayName);
        Assert.Equal("new-hash", saved.PasswordHash);
    }
}
