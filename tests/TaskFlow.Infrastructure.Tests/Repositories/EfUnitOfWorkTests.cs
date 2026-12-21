using Microsoft.EntityFrameworkCore;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Infrastructure.Tests.Repositories;

public class EfUnitOfWorkTests : SqliteDatabaseTestBase
{
    [Fact]
    public async Task AddAsync_WithoutSaveChanges_DoesNotPersist()
    {
        // Arrange
        var user = new UserAccount("Ayşe", "ayse@example.com", "hash");

        // Act
        await using (var scope = CreateScope())
        {
            await scope.Users.AddAsync(user);
            Assert.Equal(EntityState.Added, scope.Context.Entry(user).State);
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(0, await verifyContext.UserAccounts.CountAsync());
    }

    [Fact]
    public async Task Remove_WithoutSaveChanges_DoesNotDelete()
    {
        // Arrange
        var user = await SeedUserAsync();
        var project = new Project(user.Id, "Proje");
        await using (var seedContext = CreateContext())
        {
            seedContext.Projects.Add(project);
            await seedContext.SaveChangesAsync();
        }

        // Act
        await using (var scope = CreateScope())
        {
            var tracked = await scope.Projects.GetByIdAsync(user.Id, project.Id);
            scope.Projects.Remove(tracked!);
            Assert.Equal(EntityState.Deleted, scope.Context.Entry(tracked!).State);
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(1, await verifyContext.Projects.CountAsync());
    }

    [Fact]
    public async Task UpdateWithoutSaveChanges_DoesNotPersist()
    {
        // Arrange
        var user = await SeedUserAsync();

        // Act
        await using (var scope = CreateScope())
        {
            var tracked = await scope.Users.GetByIdAsync(user.Id);
            tracked!.ChangeDisplayName("Kaydedilmeyen ad");
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(user.DisplayName, (await verifyContext.UserAccounts.SingleAsync()).DisplayName);
    }

    [Fact]
    public async Task SaveChangesAsync_AcrossRepositories_PersistsAllChangesTogether()
    {
        // Arrange
        var user = new UserAccount("Ayşe", "ayse@example.com", "hash");
        var project = new Project(user.Id, "Proje");
        var workItem = new WorkItem(project.Id, "Görev");
        var notification = new Notification(user.Id, "Başlık", "Mesaj", NotificationType.DueSoon, workItem.Id);
        int affected;

        // Act
        await using (var scope = CreateScope())
        {
            await scope.Users.AddAsync(user);
            await scope.Projects.AddAsync(project);
            await scope.WorkItems.AddAsync(workItem);
            await scope.Notifications.AddAsync(notification);
            affected = await scope.UnitOfWork.SaveChangesAsync();
        }

        // Assert
        Assert.Equal(4, affected);
        await using var verifyContext = CreateContext();
        Assert.Equal(1, await verifyContext.UserAccounts.CountAsync());
        Assert.Equal(1, await verifyContext.Projects.CountAsync());
        Assert.Equal(1, await verifyContext.WorkItems.CountAsync());
        Assert.Equal(1, await verifyContext.Notifications.CountAsync());
    }

    [Fact]
    public async Task SaveChangesAsync_WhenOneChangeFails_PersistsNothing()
    {
        // Arrange
        var user = new UserAccount("Ayşe", "ayse@example.com", "hash");
        var validProject = new Project(user.Id, "Geçerli");
        var orphanProject = new Project(Guid.CreateVersion7(), "Sahipsiz");

        // Act
        await using (var scope = CreateScope())
        {
            await scope.Users.AddAsync(user);
            await scope.Projects.AddAsync(validProject);
            await scope.Projects.AddAsync(orphanProject);
            await Assert.ThrowsAsync<DbUpdateException>(() => scope.UnitOfWork.SaveChangesAsync());
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(0, await verifyContext.UserAccounts.CountAsync());
        Assert.Equal(0, await verifyContext.Projects.CountAsync());
    }

    [Fact]
    public async Task SaveChangesAsync_WithCanceledToken_ThrowsAndPersistsNothing()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act
        await using (var scope = CreateScope())
        {
            await scope.Users.AddAsync(new UserAccount("Ayşe", "ayse@example.com", "hash"));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => scope.UnitOfWork.SaveChangesAsync(cancellation.Token));
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(0, await verifyContext.UserAccounts.CountAsync());
    }
}
