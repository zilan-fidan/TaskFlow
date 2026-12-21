using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Infrastructure.Tests;

public class TaskFlowDbContextTests : SqliteDatabaseTestBase
{
    private const int SqliteConstraintUnique = 2067;
    private const int SqliteConstraintForeignKey = 787;

    // 1. Migration

    [Fact]
    public async Task Migrate_AppliesAllMigrationsInOrderAndCreatesTables()
    {
        // Arrange
        await using var context = CreateContext();

        // Act
        var applied = await context.Database.GetAppliedMigrationsAsync();
        var pending = await context.Database.GetPendingMigrationsAsync();
        var tableCount = await ExecuteScalarAsync(
            "SELECT count(*) FROM sqlite_master WHERE type = 'table' " +
            "AND name IN ('UserAccounts', 'Projects', 'WorkItems', 'Notifications')");

        // Assert
        Assert.Collection(
            applied,
            migration => Assert.EndsWith("_InitialCreate", migration),
            migration => Assert.EndsWith("_AddNotificationReminderDeadline", migration));
        Assert.Empty(pending);
        Assert.Equal(4, tableCount);
    }

    [Fact]
    public async Task Connection_UsesInMemoryDatabaseWithForeignKeysEnabled()
    {
        // Act
        var foreignKeys = await ExecuteScalarAsync("PRAGMA foreign_keys");
        await using var command = Connection.CreateCommand();
        command.CommandText = "SELECT file FROM pragma_database_list WHERE name = 'main'";
        var databaseFile = (string?)await command.ExecuteScalarAsync();

        // Assert
        Assert.Equal(":memory:", new SqliteConnectionStringBuilder(Connection.ConnectionString).DataSource);
        Assert.Equal(string.Empty, databaseFile); // Bellek içi veritabanının dosya yolu yoktur.
        Assert.Equal(1, foreignKeys);
    }

    // 2. Insert and read

    [Fact]
    public async Task SaveChanges_WithAllEntities_PersistsAndReadsBack()
    {
        // Arrange
        var (user, project, workItem, notification) = await SeedGraphAsync();

        // Act
        await using var context = CreateContext();
        var savedUser = await context.UserAccounts.SingleAsync();
        var savedProject = await context.Projects.SingleAsync();
        var savedWorkItem = await context.WorkItems.SingleAsync();
        var savedNotification = await context.Notifications.SingleAsync();

        // Assert
        Assert.Equal(user.Id, savedUser.Id);
        Assert.Equal("graph@example.com", savedUser.Email);
        Assert.Equal("Test Kullanıcı", savedUser.DisplayName);
        Assert.Equal("hashed-password", savedUser.PasswordHash);

        Assert.Equal(project.Id, savedProject.Id);
        Assert.Equal(user.Id, savedProject.OwnerId);
        Assert.Equal("Proje", savedProject.Name);

        Assert.Equal(workItem.Id, savedWorkItem.Id);
        Assert.Equal(project.Id, savedWorkItem.ProjectId);
        Assert.Equal("Görev", savedWorkItem.Title);
        Assert.Equal(WorkItemStatus.Todo, savedWorkItem.Status);

        Assert.Equal(notification.Id, savedNotification.Id);
        Assert.Equal(user.Id, savedNotification.UserId);
        Assert.Equal(workItem.Id, savedNotification.WorkItemId);
        Assert.Equal(NotificationType.DueSoon, savedNotification.Type);
    }

    // 3. Unique email

    [Fact]
    public async Task SaveChanges_WithDuplicateEmail_ThrowsUniqueConstraintViolation()
    {
        // Arrange
        await SeedUserAsync("duplicate@example.com");
        await using var context = CreateContext();
        context.UserAccounts.Add(new UserAccount("Başka", "  DUPLICATE@Example.com ", "other-hash"));

        // Act
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        // Assert
        var sqliteException = Assert.IsType<SqliteException>(exception.InnerException);
        Assert.Equal(SqliteConstraintUnique, sqliteException.SqliteExtendedErrorCode);
        Assert.Equal(1, await ExecuteScalarAsync("SELECT count(*) FROM UserAccounts"));
    }

    // 4-5. Foreign keys

    [Fact]
    public async Task SaveChanges_ProjectWithUnknownOwner_ThrowsForeignKeyViolation()
    {
        // Arrange
        await using var context = CreateContext();
        context.Projects.Add(new Project(Guid.CreateVersion7(), "Sahipsiz proje"));

        // Act
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        // Assert
        var sqliteException = Assert.IsType<SqliteException>(exception.InnerException);
        Assert.Equal(SqliteConstraintForeignKey, sqliteException.SqliteExtendedErrorCode);
        Assert.Equal(0, await ExecuteScalarAsync("SELECT count(*) FROM Projects"));
    }

    [Fact]
    public async Task SaveChanges_WorkItemWithUnknownProject_ThrowsForeignKeyViolation()
    {
        // Arrange
        await using var context = CreateContext();
        context.WorkItems.Add(new WorkItem(Guid.CreateVersion7(), "Projesiz görev"));

        // Act
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        // Assert
        var sqliteException = Assert.IsType<SqliteException>(exception.InnerException);
        Assert.Equal(SqliteConstraintForeignKey, sqliteException.SqliteExtendedErrorCode);
        Assert.Equal(0, await ExecuteScalarAsync("SELECT count(*) FROM WorkItems"));
    }

    // 6-8. Delete behaviors (ExecuteDelete bypasses the change tracker, so the database does the work)

    [Fact]
    public async Task DeleteUser_CascadesToProjectsWorkItemsAndNotifications()
    {
        // Arrange
        var (user, _, _, _) = await SeedGraphAsync();
        var otherUser = await SeedUserAsync("other@example.com");

        // Act
        await using (var context = CreateContext())
        {
            await context.UserAccounts.Where(u => u.Id == user.Id).ExecuteDeleteAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(otherUser.Id, (await verifyContext.UserAccounts.SingleAsync()).Id);
        Assert.Equal(0, await verifyContext.Projects.CountAsync());
        Assert.Equal(0, await verifyContext.WorkItems.CountAsync());
        Assert.Equal(0, await verifyContext.Notifications.CountAsync());
    }

    [Fact]
    public async Task DeleteProject_CascadesToWorkItems()
    {
        // Arrange
        var (user, project, _, _) = await SeedGraphAsync();
        var otherProject = new Project(user.Id, "Diğer proje");
        var otherWorkItem = new WorkItem(otherProject.Id, "Diğer görev");
        await using (var seedContext = CreateContext())
        {
            seedContext.AddRange(otherProject, otherWorkItem);
            await seedContext.SaveChangesAsync();
        }

        // Act
        await using (var context = CreateContext())
        {
            await context.Projects.Where(p => p.Id == project.Id).ExecuteDeleteAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(otherProject.Id, (await verifyContext.Projects.SingleAsync()).Id);
        Assert.Equal(otherWorkItem.Id, (await verifyContext.WorkItems.SingleAsync()).Id);
        Assert.Equal(1, await verifyContext.UserAccounts.CountAsync());
    }

    [Fact]
    public async Task DeleteWorkItem_SetsNotificationWorkItemIdToNull()
    {
        // Arrange
        var (_, _, workItem, notification) = await SeedGraphAsync();

        // Act
        await using (var context = CreateContext())
        {
            await context.WorkItems.Where(w => w.Id == workItem.Id).ExecuteDeleteAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        var savedNotification = await verifyContext.Notifications.SingleAsync();
        Assert.Equal(notification.Id, savedNotification.Id);
        Assert.Null(savedNotification.WorkItemId);
    }

    [Fact]
    public async Task RemoveUntrackedUser_StillCascadesInDatabase()
    {
        // Arrange
        var (user, _, _, _) = await SeedGraphAsync();

        // Act: yalnızca kullanıcı yüklenir; bağlı kayıtlar change tracker'da değildir.
        await using (var context = CreateContext())
        {
            var loadedUser = await context.UserAccounts.SingleAsync(u => u.Id == user.Id);
            context.UserAccounts.Remove(loadedUser);
            await context.SaveChangesAsync();
        }

        // Assert
        Assert.Equal(0, await ExecuteScalarAsync("SELECT count(*) FROM Projects"));
        Assert.Equal(0, await ExecuteScalarAsync("SELECT count(*) FROM WorkItems"));
        Assert.Equal(0, await ExecuteScalarAsync("SELECT count(*) FROM Notifications"));
    }

    // 9. UTC

    [Fact]
    public async Task ReadDates_ReturnUtcKindWithSameValues()
    {
        // Arrange
        var user = await SeedUserAsync();
        var project = new Project(user.Id, "Proje");
        var dueAtUtc = new DateTime(2027, 5, 10, 14, 30, 15, 123, DateTimeKind.Utc);
        var workItem = new WorkItem(project.Id, "Görev", dueAtUtc: dueAtUtc);
        workItem.Complete();
        var notification = new Notification(user.Id, "Başlık", "Mesaj", NotificationType.Overdue);
        notification.MarkAsRead();

        await using (var seedContext = CreateContext())
        {
            seedContext.AddRange(project, workItem, notification);
            await seedContext.SaveChangesAsync();
        }

        // Act
        await using var context = CreateContext();
        var savedUser = await context.UserAccounts.SingleAsync();
        var savedProject = await context.Projects.SingleAsync();
        var savedWorkItem = await context.WorkItems.SingleAsync();
        var savedNotification = await context.Notifications.SingleAsync();

        // Assert
        DateTime[] dates =
        [
            savedUser.CreatedAtUtc, savedUser.UpdatedAtUtc,
            savedProject.CreatedAtUtc, savedProject.UpdatedAtUtc,
            savedWorkItem.CreatedAtUtc, savedWorkItem.UpdatedAtUtc,
            savedWorkItem.DueAtUtc!.Value, savedWorkItem.CompletedAtUtc!.Value,
            savedNotification.CreatedAtUtc, savedNotification.ReadAtUtc!.Value
        ];
        Assert.All(dates, date => Assert.Equal(DateTimeKind.Utc, date.Kind));

        Assert.Equal(dueAtUtc, savedWorkItem.DueAtUtc);
        Assert.Equal(workItem.CompletedAtUtc, savedWorkItem.CompletedAtUtc);
        Assert.Equal(workItem.CreatedAtUtc, savedWorkItem.CreatedAtUtc);
        Assert.Equal(notification.ReadAtUtc, savedNotification.ReadAtUtc);
    }

    [Fact]
    public async Task UpdateDetails_WithDueDateLoadedFromDatabase_DoesNotThrow()
    {
        // Arrange
        var user = await SeedUserAsync();
        var project = new Project(user.Id, "Proje");
        var workItem = new WorkItem(project.Id, "Görev", dueAtUtc: new DateTime(2027, 1, 1, 9, 0, 0, DateTimeKind.Utc));
        await using (var seedContext = CreateContext())
        {
            seedContext.AddRange(project, workItem);
            await seedContext.SaveChangesAsync();
        }

        // Act
        await using (var context = CreateContext())
        {
            var loaded = await context.WorkItems.SingleAsync();
            loaded.UpdateDetails("Yeni başlık", loaded.Description, loaded.DueAtUtc);
            await context.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal("Yeni başlık", (await verifyContext.WorkItems.SingleAsync()).Title);
    }

    // 10. Enums

    [Theory]
    [InlineData(WorkItemStatus.Todo, WorkItemPriority.Low)]
    [InlineData(WorkItemStatus.InProgress, WorkItemPriority.Medium)]
    [InlineData(WorkItemStatus.Done, WorkItemPriority.High)]
    public async Task SaveWorkItem_PersistsStatusAndPriorityAsIntegers(WorkItemStatus status, WorkItemPriority priority)
    {
        // Arrange
        var user = await SeedUserAsync();
        var project = new Project(user.Id, "Proje");
        var workItem = new WorkItem(project.Id, "Görev", priority: priority);
        workItem.ChangeStatus(status);

        await using (var seedContext = CreateContext())
        {
            seedContext.AddRange(project, workItem);
            await seedContext.SaveChangesAsync();
        }

        // Act
        await using var context = CreateContext();
        var saved = await context.WorkItems.SingleAsync();
        var rawStatus = await ExecuteScalarAsync("SELECT Status FROM WorkItems");
        var rawPriority = await ExecuteScalarAsync("SELECT Priority FROM WorkItems");

        // Assert
        Assert.Equal(status, saved.Status);
        Assert.Equal(priority, saved.Priority);
        Assert.Equal((long)status, rawStatus);
        Assert.Equal((long)priority, rawPriority);
    }

    [Fact]
    public async Task SaveNotification_PersistsTypeAsInteger()
    {
        // Arrange
        var user = await SeedUserAsync();
        await using (var seedContext = CreateContext())
        {
            seedContext.Notifications.Add(new Notification(user.Id, "Başlık", "Mesaj", NotificationType.StatusChanged));
            await seedContext.SaveChangesAsync();
        }

        // Act
        await using var context = CreateContext();
        var saved = await context.Notifications.SingleAsync();
        var rawType = await ExecuteScalarAsync("SELECT Type FROM Notifications");

        // Assert
        Assert.Equal(NotificationType.StatusChanged, saved.Type);
        Assert.Equal((long)NotificationType.StatusChanged, rawType);
    }

    // 11. IsRead

    [Fact]
    public async Task ReadNotifications_IsReadReflectsReadAtUtc()
    {
        // Arrange
        var user = await SeedUserAsync();
        var unread = new Notification(user.Id, "Okunmamış", "Mesaj", NotificationType.DueSoon);
        var read = new Notification(user.Id, "Okunmuş", "Mesaj", NotificationType.DueSoon);
        read.MarkAsRead();

        await using (var seedContext = CreateContext())
        {
            seedContext.Notifications.AddRange(unread, read);
            await seedContext.SaveChangesAsync();
        }

        // Act
        await using var context = CreateContext();
        var savedUnread = await context.Notifications.SingleAsync(n => n.Id == unread.Id);
        var savedRead = await context.Notifications.SingleAsync(n => n.Id == read.Id);
        var isReadColumnCount = await ExecuteScalarAsync(
            "SELECT count(*) FROM pragma_table_info('Notifications') WHERE name = 'IsRead'");

        // Assert
        Assert.False(savedUnread.IsRead);
        Assert.Null(savedUnread.ReadAtUtc);
        Assert.True(savedRead.IsRead);
        Assert.NotNull(savedRead.ReadAtUtc);
        Assert.Equal(0, isReadColumnCount);
    }

    [Fact]
    public async Task MarkAsUnread_PersistsNullReadAtUtc()
    {
        // Arrange
        var user = await SeedUserAsync();
        var notification = new Notification(user.Id, "Başlık", "Mesaj", NotificationType.DueSoon);
        notification.MarkAsRead();
        await using (var seedContext = CreateContext())
        {
            seedContext.Notifications.Add(notification);
            await seedContext.SaveChangesAsync();
        }

        // Act
        await using (var context = CreateContext())
        {
            var loaded = await context.Notifications.SingleAsync();
            loaded.MarkAsUnread();
            await context.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        var saved = await verifyContext.Notifications.SingleAsync();
        Assert.False(saved.IsRead);
        Assert.Null(saved.ReadAtUtc);
    }

    // 12. Nullable fields

    [Fact]
    public async Task SaveEntities_WithNullOptionalFields_PersistsNulls()
    {
        // Arrange
        var user = await SeedUserAsync();
        var project = new Project(user.Id, "Proje");
        var workItem = new WorkItem(project.Id, "Görev");
        var notification = new Notification(user.Id, "Başlık", "Mesaj", NotificationType.DueSoon);

        await using (var seedContext = CreateContext())
        {
            seedContext.AddRange(project, workItem, notification);
            await seedContext.SaveChangesAsync();
        }

        // Act
        await using var context = CreateContext();
        var savedProject = await context.Projects.SingleAsync();
        var savedWorkItem = await context.WorkItems.SingleAsync();
        var savedNotification = await context.Notifications.SingleAsync();

        // Assert
        Assert.Null(savedProject.Description);
        Assert.Null(savedWorkItem.Description);
        Assert.Null(savedWorkItem.DueAtUtc);
        Assert.Null(savedWorkItem.CompletedAtUtc);
        Assert.Null(savedNotification.WorkItemId);
        Assert.Null(savedNotification.ReadAtUtc);
        Assert.Equal(1, await ExecuteScalarAsync(
            "SELECT count(*) FROM WorkItems WHERE Description IS NULL AND DueAtUtc IS NULL AND CompletedAtUtc IS NULL"));
    }

    [Fact]
    public async Task SaveEntities_WithOptionalFieldsSet_PersistsValues()
    {
        // Arrange
        var user = await SeedUserAsync();
        var project = new Project(user.Id, "Proje", "Proje açıklaması");
        var dueAtUtc = new DateTime(2027, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        var workItem = new WorkItem(project.Id, "Görev", "Görev açıklaması", dueAtUtc: dueAtUtc);

        await using (var seedContext = CreateContext())
        {
            seedContext.AddRange(project, workItem);
            await seedContext.SaveChangesAsync();
        }

        // Act
        await using var context = CreateContext();
        var savedProject = await context.Projects.SingleAsync();
        var savedWorkItem = await context.WorkItems.SingleAsync();

        // Assert
        Assert.Equal("Proje açıklaması", savedProject.Description);
        Assert.Equal("Görev açıklaması", savedWorkItem.Description);
        Assert.Equal(dueAtUtc, savedWorkItem.DueAtUtc);
    }

    [Fact]
    public async Task ReopenWorkItem_PersistsNullCompletedAtUtc()
    {
        // Arrange
        var user = await SeedUserAsync();
        var project = new Project(user.Id, "Proje");
        var workItem = new WorkItem(project.Id, "Görev");
        workItem.Complete();
        await using (var seedContext = CreateContext())
        {
            seedContext.AddRange(project, workItem);
            await seedContext.SaveChangesAsync();
        }

        // Act
        await using (var context = CreateContext())
        {
            var loaded = await context.WorkItems.SingleAsync();
            loaded.Reopen();
            await context.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        var saved = await verifyContext.WorkItems.SingleAsync();
        Assert.Equal(WorkItemStatus.Todo, saved.Status);
        Assert.Null(saved.CompletedAtUtc);
    }
}
