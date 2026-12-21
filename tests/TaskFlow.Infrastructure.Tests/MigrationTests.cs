using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.Infrastructure.Tests;

public class MigrationTests : SqliteDatabaseTestBase
{
    private static readonly DateTime Due = new(2027, 3, 10, 9, 0, 0, DateTimeKind.Utc);

    private async Task<(UserAccount User, WorkItem WorkItem)> SeedUserWithWorkItemAsync()
    {
        var user = new UserAccount("Kullanıcı", "user@example.com", "hash");
        var project = new Project(user.Id, "Proje");
        var workItem = new WorkItem(project.Id, "Görev", dueAtUtc: Due);
        await using var context = CreateContext();
        context.AddRange(user, project, workItem);
        await context.SaveChangesAsync();
        return (user, workItem);
    }

    private static Notification Reminder(Guid userId, Guid workItemId, NotificationType type, DateTime due) =>
        Notification.CreateDeadlineReminder(userId, workItemId, type, due, "Başlık", "Mesaj");

    [Fact]
    public async Task AddNotificationReminderDeadline_AddsNullableReminderColumn()
    {
        // Act
        await using var command = Connection.CreateCommand();
        command.CommandText = "SELECT type, \"notnull\" FROM pragma_table_info('Notifications') WHERE name = 'ReminderDueAtUtc'";
        await using var reader = await command.ExecuteReaderAsync();

        // Assert
        Assert.True(await reader.ReadAsync());
        Assert.Equal("TEXT", reader.GetString(0));
        Assert.Equal(0, reader.GetInt64(1));
    }

    [Fact]
    public async Task AddNotificationReminderDeadline_CreatesFilteredUniqueIndex()
    {
        // Act
        await using var command = Connection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = 'IX_Notifications_DeadlineReminder'";
        var sql = (string?)await command.ExecuteScalarAsync();

        // Assert
        Assert.NotNull(sql);
        Assert.StartsWith("CREATE UNIQUE INDEX", sql);
        Assert.Contains("(\"UserId\", \"WorkItemId\", \"Type\", \"ReminderDueAtUtc\")", sql);
        Assert.Contains("WHERE \"WorkItemId\" IS NOT NULL AND \"ReminderDueAtUtc\" IS NOT NULL", sql);
    }

    [Fact]
    public async Task UniqueIndex_RejectsDuplicateReminderForSameWorkItemTypeAndDueDate()
    {
        // Arrange
        var (user, workItem) = await SeedUserWithWorkItemAsync();
        await using (var context = CreateContext())
        {
            context.Notifications.Add(Reminder(user.Id, workItem.Id, NotificationType.DueSoon, Due));
            await context.SaveChangesAsync();
        }

        // Act
        await using var duplicateContext = CreateContext();
        duplicateContext.Notifications.Add(Reminder(user.Id, workItem.Id, NotificationType.DueSoon, Due));
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => duplicateContext.SaveChangesAsync());

        // Assert
        var sqliteException = Assert.IsType<SqliteException>(exception.InnerException);
        Assert.Equal(2067, sqliteException.SqliteExtendedErrorCode);
    }

    [Fact]
    public async Task UniqueIndex_AllowsDifferentTypeOrDueDateForSameWorkItem()
    {
        // Arrange
        var (user, workItem) = await SeedUserWithWorkItemAsync();

        // Act
        await using (var context = CreateContext())
        {
            context.Notifications.AddRange(
                Reminder(user.Id, workItem.Id, NotificationType.DueSoon, Due),
                Reminder(user.Id, workItem.Id, NotificationType.Overdue, Due),
                Reminder(user.Id, workItem.Id, NotificationType.DueSoon, Due.AddDays(1)));
            await context.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(3, await verifyContext.Notifications.CountAsync());
    }

    [Fact]
    public async Task UniqueIndex_DoesNotRestrictStatusChangedNotifications()
    {
        // Arrange
        var (user, workItem) = await SeedUserWithWorkItemAsync();

        // Act: aynı görev için tekrarlanan StatusChanged bildirimleri (ReminderDueAtUtc = null).
        await using (var context = CreateContext())
        {
            context.Notifications.AddRange(
                new Notification(user.Id, "Durum", "Mesaj 1", NotificationType.StatusChanged, workItem.Id),
                new Notification(user.Id, "Durum", "Mesaj 2", NotificationType.StatusChanged, workItem.Id),
                new Notification(user.Id, "Durum", "Mesaj 3", NotificationType.StatusChanged));
            await context.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(3, await verifyContext.Notifications.CountAsync(n => n.Type == NotificationType.StatusChanged));
    }

    [Fact]
    public async Task UniqueIndex_IgnoresRemindersWhoseWorkItemWasDeleted()
    {
        // Arrange: iki ayrı görevin aynı tarihli hatırlatmaları; görevler silinince WorkItemId null olur.
        var (user, firstItem) = await SeedUserWithWorkItemAsync();
        WorkItem secondItem;
        await using (var context = CreateContext())
        {
            secondItem = new WorkItem(firstItem.ProjectId, "İkinci", dueAtUtc: Due);
            context.WorkItems.Add(secondItem);
            context.Notifications.AddRange(
                Reminder(user.Id, firstItem.Id, NotificationType.Overdue, Due),
                Reminder(user.Id, secondItem.Id, NotificationType.Overdue, Due));
            await context.SaveChangesAsync();
        }

        // Act
        await using (var context = CreateContext())
        {
            await context.WorkItems.ExecuteDeleteAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        var notifications = await verifyContext.Notifications.ToListAsync();
        Assert.Equal(2, notifications.Count);
        Assert.All(notifications, n => Assert.Null(n.WorkItemId));
    }

    [Fact]
    public async Task ReminderDueAtUtc_RoundTripsAsUtc()
    {
        // Arrange
        var (user, workItem) = await SeedUserWithWorkItemAsync();
        await using (var context = CreateContext())
        {
            context.Notifications.Add(Reminder(user.Id, workItem.Id, NotificationType.DueSoon, Due));
            await context.SaveChangesAsync();
        }

        // Act
        await using var verifyContext = CreateContext();
        var saved = await verifyContext.Notifications.SingleAsync();

        // Assert
        Assert.Equal(Due, saved.ReminderDueAtUtc);
        Assert.Equal(DateTimeKind.Utc, saved.ReminderDueAtUtc!.Value.Kind);
    }

    [Fact]
    public async Task UpgradeFromInitialCreate_PreservesExistingData()
    {
        // Arrange: ayrı bir bellek içi veritabanı yalnızca InitialCreate'e kadar migrate edilir.
        await using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = ":memory:", ForeignKeys = true }.ToString());
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<TaskFlowDbContext>().UseSqlite(connection).Options;

        await using (var context = new TaskFlowDbContext(options))
        {
            await context.GetService<IMigrator>().MigrateAsync("InitialCreate");
        }

        var userId = Guid.CreateVersion7().ToString().ToUpperInvariant();
        var notificationId = Guid.CreateVersion7().ToString().ToUpperInvariant();
        await using (var insert = connection.CreateCommand())
        {
            insert.CommandText = $"""
                INSERT INTO UserAccounts (Id, DisplayName, Email, PasswordHash, CreatedAtUtc, UpdatedAtUtc)
                VALUES ('{userId}', 'Eski', 'eski@example.com', 'hash', '2026-01-01 00:00:00', '2026-01-01 00:00:00');
                INSERT INTO Notifications (Id, UserId, WorkItemId, Title, Message, Type, CreatedAtUtc, ReadAtUtc)
                VALUES ('{notificationId}', '{userId}', NULL, 'Eski bildirim', 'Mesaj', 2, '2026-01-01 00:00:00', NULL);
                """;
            await insert.ExecuteNonQueryAsync();
        }

        // Act
        await using (var context = new TaskFlowDbContext(options))
        {
            await context.Database.MigrateAsync();
        }

        // Assert
        await using var verifyContext = new TaskFlowDbContext(options);
        Assert.Empty(await verifyContext.Database.GetPendingMigrationsAsync());
        var user = await verifyContext.UserAccounts.SingleAsync();
        Assert.Equal("eski@example.com", user.Email);
        var notification = await verifyContext.Notifications.SingleAsync();
        Assert.Equal("Eski bildirim", notification.Title);
        Assert.Equal(NotificationType.StatusChanged, notification.Type);
        Assert.Null(notification.ReminderDueAtUtc);
    }
}
