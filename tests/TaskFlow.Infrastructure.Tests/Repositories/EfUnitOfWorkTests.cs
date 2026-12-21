using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Exceptions;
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

    // Duplicate email translation

    [Fact]
    public async Task SaveChangesAsync_WithDuplicateEmail_ThrowsDuplicateEmailException()
    {
        // Arrange
        await SeedUserAsync("ayse@example.com");

        // Act
        DuplicateEmailException exception;
        await using (var scope = CreateScope())
        {
            await scope.Users.AddAsync(new UserAccount("Başka", "AYSE@example.com", "hash"));
            exception = await Assert.ThrowsAsync<DuplicateEmailException>(() => scope.UnitOfWork.SaveChangesAsync());
        }

        // Assert
        var dbUpdateException = Assert.IsType<DbUpdateException>(exception.InnerException);
        Assert.IsType<SqliteException>(dbUpdateException.InnerException);
        Assert.DoesNotContain("ayse@example.com", exception.Message);
        await using var verifyContext = CreateContext();
        Assert.Equal(1, await verifyContext.UserAccounts.CountAsync());
    }

    [Fact]
    public async Task SaveChangesAsync_WithDuplicatePrimaryKey_IsNotTranslated()
    {
        // Arrange: farklı e-postalı ama aynı Id'li kullanıcı; yalnızca UserAccounts.Id kısıtı ihlal edilir.
        // Id'nin setter'ı private olduğu için test amacıyla yansıma (reflection) ile atanır.
        var existing = await SeedUserAsync("ayse@example.com");
        var clash = new UserAccount("Başka", "baska@example.com", "hash");
        typeof(UserAccount).GetProperty(nameof(UserAccount.Id))!.SetValue(clash, existing.Id);

        // Act
        await using var scope = CreateScope();
        await scope.Users.AddAsync(clash);
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => scope.UnitOfWork.SaveChangesAsync());

        // Assert
        var sqliteException = Assert.IsType<SqliteException>(exception.InnerException);
        Assert.Contains("UserAccounts.Id", sqliteException.Message);
    }

    [Fact]
    public async Task SaveChangesAsync_WithForeignKeyViolation_IsNotTranslated()
    {
        // Arrange
        await using var scope = CreateScope();
        await scope.Projects.AddAsync(new Project(Guid.CreateVersion7(), "Sahipsiz"));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => scope.UnitOfWork.SaveChangesAsync());
        Assert.IsType<SqliteException>(exception.InnerException);
    }

    [Fact]
    public async Task SaveChangesAsync_WithDuplicateDeadlineReminder_ThrowsDuplicateDeadlineReminderException()
    {
        // Arrange
        var due = new DateTime(2027, 3, 10, 9, 0, 0, DateTimeKind.Utc);
        var user = await SeedUserAsync();
        var project = new Project(user.Id, "Proje");
        var workItem = new WorkItem(project.Id, "Görev", dueAtUtc: due);
        await using (var seedContext = CreateContext())
        {
            seedContext.AddRange(project, workItem,
                Notification.CreateDeadlineReminder(user.Id, workItem.Id, NotificationType.DueSoon, due, "Başlık", "Mesaj"));
            await seedContext.SaveChangesAsync();
        }

        // Act
        DuplicateDeadlineReminderException exception;
        await using (var scope = CreateScope())
        {
            await scope.Notifications.AddAsync(
                Notification.CreateDeadlineReminder(user.Id, workItem.Id, NotificationType.DueSoon, due, "Başlık", "Mesaj"));
            exception = await Assert.ThrowsAsync<DuplicateDeadlineReminderException>(() => scope.UnitOfWork.SaveChangesAsync());
        }

        // Assert
        Assert.IsType<SqliteException>(Assert.IsType<DbUpdateException>(exception.InnerException).InnerException);
        await using var verifyContext = CreateContext();
        Assert.Equal(1, await verifyContext.Notifications.CountAsync());
    }
}
