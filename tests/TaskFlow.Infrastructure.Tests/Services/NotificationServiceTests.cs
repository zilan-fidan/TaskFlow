using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Common;
using TaskFlow.Application.Services;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Persistence.Repositories;
using TaskFlow.Infrastructure.Tests.TestDoubles;

namespace TaskFlow.Infrastructure.Tests.Services;

public class NotificationServiceTests : SqliteDatabaseTestBase
{
    private sealed class ServiceScope : IAsyncDisposable
    {
        public required TaskFlowDbContext Context { get; init; }
        public required TrackingUnitOfWork UnitOfWork { get; init; }
        public required CommandCountingInterceptor Commands { get; init; }
        public required NotificationService Service { get; init; }

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private ServiceScope CreateServiceScope(Exception? saveFailure = null)
    {
        var commands = new CommandCountingInterceptor();
        var options = new DbContextOptionsBuilder<TaskFlowDbContext>()
            .UseSqlite(Connection)
            .AddInterceptors(commands)
            .Options;
        var context = new TaskFlowDbContext(options);
        var unitOfWork = new TrackingUnitOfWork(new EfUnitOfWork(context)) { FailWith = saveFailure };
        var service = new NotificationService(new NotificationRepository(context), unitOfWork);
        return new ServiceScope { Context = context, UnitOfWork = unitOfWork, Commands = commands, Service = service };
    }

    private async Task SeedAsync(params object[] entities)
    {
        await using var context = CreateContext();
        context.AddRange(entities);
        await context.SaveChangesAsync();
    }

    private static Notification Note(Guid userId, string title = "Başlık", bool read = false)
    {
        var notification = new Notification(userId, title, "Mesaj", NotificationType.StatusChanged);
        if (read)
        {
            notification.MarkAsRead();
        }

        return notification;
    }

    private async Task<Notification> LoadAsync(Guid notificationId)
    {
        await using var context = CreateContext();
        return await context.Notifications.SingleAsync(n => n.Id == notificationId);
    }

    // Listing

    [Fact]
    public async Task GetNotificationsAsync_ReturnsOwnNotificationsNewestFirstWithAllFields()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var project = new Project(owner.Id, "Proje");
        var due = new DateTime(2027, 3, 10, 9, 0, 0, DateTimeKind.Utc);
        var workItem = new WorkItem(project.Id, "Görev", dueAtUtc: due);
        var reminder = Notification.CreateDeadlineReminder(owner.Id, workItem.Id, NotificationType.DueSoon, due, "Yakında", "Mesaj");
        var plain = Note(owner.Id, "Düz", read: true);
        await SeedAsync(project, workItem, plain, reminder, Note(stranger.Id, "Yabancı"));

        var expectedIds = new[] { plain, reminder }
            .OrderByDescending(n => n.CreatedAtUtc)
            .ThenByDescending(n => n.Id)
            .Select(n => n.Id);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetNotificationsAsync(owner.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        var notifications = result.Value!;
        Assert.Equal(expectedIds, notifications.Select(n => n.Id));

        var reminderDto = notifications.Single(n => n.Id == reminder.Id);
        Assert.Equal(workItem.Id, reminderDto.WorkItemId);
        Assert.Equal("Yakında", reminderDto.Title);
        Assert.Equal("Mesaj", reminderDto.Message);
        Assert.Equal(NotificationType.DueSoon, reminderDto.Type);
        Assert.Equal(due, reminderDto.ReminderDueAtUtc);
        Assert.False(reminderDto.IsRead);
        Assert.Null(reminderDto.ReadAtUtc);
        Assert.Equal(DateTimeKind.Utc, reminderDto.CreatedAtUtc.Kind);

        var plainDto = notifications.Single(n => n.Id == plain.Id);
        Assert.Null(plainDto.WorkItemId);
        Assert.Null(plainDto.ReminderDueAtUtc);
        Assert.True(plainDto.IsRead);
        Assert.NotNull(plainDto.ReadAtUtc);
    }

    [Fact]
    public async Task GetNotificationsAsync_UnreadOnly_ReturnsOnlyUnreadNewestFirst()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var unread = Enumerable.Range(0, 3).Select(i => Note(owner.Id, $"Okunmamış {i}")).ToList();
        await SeedAsync([.. unread, Note(owner.Id, "Okunmuş", read: true)]);
        var expectedIds = unread.OrderByDescending(n => n.CreatedAtUtc).ThenByDescending(n => n.Id).Select(n => n.Id);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetNotificationsAsync(owner.Id, unreadOnly: true);

        // Assert
        var notifications = result.Value!;
        Assert.Equal(expectedIds, notifications.Select(n => n.Id));
        Assert.All(notifications, n => Assert.False(n.IsRead));
    }

    [Fact]
    public async Task GetNotificationsAsync_UserWithoutNotifications_ReturnsEmptyList()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        await SeedAsync(Note(owner.Id));
        await using var scope = CreateServiceScope();

        // Act
        var all = await scope.Service.GetNotificationsAsync(stranger.Id);
        var unread = await scope.Service.GetNotificationsAsync(stranger.Id, unreadOnly: true);

        // Assert
        Assert.Empty(all.Value!);
        Assert.Empty(unread.Value!);
    }

    // Unread count

    [Fact]
    public async Task GetUnreadCountAsync_CountsOwnUnreadInDatabase()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        await SeedAsync(Note(owner.Id), Note(owner.Id), Note(owner.Id, read: true), Note(stranger.Id));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetUnreadCountAsync(owner.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(2, result.Value);
        var command = Assert.Single(scope.Commands.Commands);
        Assert.Contains("COUNT(*)", command, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(scope.Context.ChangeTracker.Entries());
    }

    [Fact]
    public async Task GetUnreadCountAsync_UserWithoutNotifications_ReturnsZero()
    {
        // Arrange
        var user = await SeedUserAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetUnreadCountAsync(user.Id);

        // Assert
        Assert.Equal(0, result.Value);
    }

    // Mark as read / unread

    [Fact]
    public async Task MarkAsReadAsync_UnreadNotification_MarksAndSavesOnce()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var notification = Note(owner.Id);
        await SeedAsync(notification);
        await using var scope = CreateServiceScope();
        var before = DateTime.UtcNow;

        // Act
        var result = await scope.Service.MarkAsReadAsync(owner.Id, notification.Id);
        var after = DateTime.UtcNow;

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.True(result.Value!.IsRead);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);
        var saved = await LoadAsync(notification.Id);
        Assert.True(saved.IsRead);
        Assert.InRange(saved.ReadAtUtc!.Value, before, after);
        Assert.Equal(saved.ReadAtUtc, result.Value.ReadAtUtc);
    }

    [Fact]
    public async Task MarkAsReadAsync_AlreadyRead_KeepsReadAtUtcAndDoesNotSave()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var notification = Note(owner.Id, read: true);
        await SeedAsync(notification);
        var originalReadAt = (await LoadAsync(notification.Id)).ReadAtUtc;
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.MarkAsReadAsync(owner.Id, notification.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(originalReadAt, result.Value!.ReadAtUtc);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        Assert.Equal(originalReadAt, (await LoadAsync(notification.Id)).ReadAtUtc);
    }

    [Fact]
    public async Task MarkAsUnreadAsync_ReadNotification_ClearsAndSavesOnce()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var notification = Note(owner.Id, read: true);
        await SeedAsync(notification);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.MarkAsUnreadAsync(owner.Id, notification.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.False(result.Value!.IsRead);
        Assert.Null(result.Value.ReadAtUtc);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);
        Assert.False((await LoadAsync(notification.Id)).IsRead);
    }

    [Fact]
    public async Task MarkAsUnreadAsync_AlreadyUnread_DoesNotSave()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var notification = Note(owner.Id);
        await SeedAsync(notification);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.MarkAsUnreadAsync(owner.Id, notification.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        Assert.False(scope.Context.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task MarkAsReadAndUnread_OtherUsersAndUnknownNotification_ReturnIdenticalNotFound()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var unreadNote = Note(owner.Id);
        var readNote = Note(owner.Id, read: true);
        await SeedAsync(unreadNote, readNote);
        await using var scope = CreateServiceScope();

        // Act
        var foreignRead = await scope.Service.MarkAsReadAsync(stranger.Id, unreadNote.Id);
        var unknownRead = await scope.Service.MarkAsReadAsync(stranger.Id, Guid.CreateVersion7());
        var foreignUnread = await scope.Service.MarkAsUnreadAsync(stranger.Id, readNote.Id);
        var unknownUnread = await scope.Service.MarkAsUnreadAsync(owner.Id, Guid.CreateVersion7());

        // Assert
        Assert.All(
            new[] { foreignRead, unknownRead, foreignUnread, unknownUnread },
            result =>
            {
                Assert.Equal(ServiceResultStatus.NotFound, result.Status);
                Assert.Equal(unknownRead.ErrorMessage, result.ErrorMessage);
                Assert.Null(result.Value);
            });
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        Assert.False((await LoadAsync(unreadNote.Id)).IsRead);
        Assert.True((await LoadAsync(readNote.Id)).IsRead);
    }

    // Mark all as read

    [Fact]
    public async Task MarkAllAsReadAsync_MarksAllOwnUnreadWithSingleSave()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var alreadyRead = Note(owner.Id, read: true);
        var strangerNote = Note(stranger.Id);
        await SeedAsync(Note(owner.Id), Note(owner.Id), Note(owner.Id), alreadyRead, strangerNote);
        var alreadyReadAt = (await LoadAsync(alreadyRead.Id)).ReadAtUtc;
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.MarkAllAsReadAsync(owner.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(3, result.Value);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);

        await using var verifyContext = CreateContext();
        var ownerNotes = await verifyContext.Notifications.Where(n => n.UserId == owner.Id).ToListAsync();
        Assert.All(ownerNotes, n => Assert.True(n.IsRead));
        Assert.Equal(alreadyReadAt, ownerNotes.Single(n => n.Id == alreadyRead.Id).ReadAtUtc);
        Assert.False((await LoadAsync(strangerNote.Id)).IsRead);
    }

    [Fact]
    public async Task MarkAllAsReadAsync_NothingUnread_ReturnsZeroWithoutSaving()
    {
        // Arrange
        var owner = await SeedUserAsync();
        await SeedAsync(Note(owner.Id, read: true));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.MarkAllAsReadAsync(owner.Id);

        // Assert
        Assert.Equal(0, result.Value);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task MarkAllAsReadAsync_ThenUnreadCount_IsZero()
    {
        // Arrange
        var owner = await SeedUserAsync();
        await SeedAsync(Note(owner.Id), Note(owner.Id));
        await using (var scope = CreateServiceScope())
        {
            await scope.Service.MarkAllAsReadAsync(owner.Id);
        }

        // Act
        await using var verifyScope = CreateServiceScope();
        var count = await verifyScope.Service.GetUnreadCountAsync(owner.Id);

        // Assert
        Assert.Equal(0, count.Value);
    }

    // Invalid input

    [Fact]
    public async Task Operations_WithEmptyIds_ReturnInvalidInputWithoutQuerying()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var notification = Note(owner.Id);
        await SeedAsync(notification);
        await using var scope = CreateServiceScope();

        // Act
        var statuses = new[]
        {
            (await scope.Service.GetNotificationsAsync(Guid.Empty)).Status,
            (await scope.Service.GetNotificationsAsync(Guid.Empty, unreadOnly: true)).Status,
            (await scope.Service.GetUnreadCountAsync(Guid.Empty)).Status,
            (await scope.Service.MarkAsReadAsync(Guid.Empty, notification.Id)).Status,
            (await scope.Service.MarkAsReadAsync(owner.Id, Guid.Empty)).Status,
            (await scope.Service.MarkAsUnreadAsync(Guid.Empty, notification.Id)).Status,
            (await scope.Service.MarkAsUnreadAsync(owner.Id, Guid.Empty)).Status,
            (await scope.Service.MarkAllAsReadAsync(Guid.Empty)).Status
        };

        // Assert
        Assert.All(statuses, status => Assert.Equal(ServiceResultStatus.InvalidInput, status));
        Assert.Empty(scope.Commands.Commands);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
    }

    // Errors and cancellation

    [Fact]
    public async Task MarkAllAsReadAsync_WhenSaveFails_PropagatesExceptionAndKeepsData()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var notification = Note(owner.Id);
        await SeedAsync(notification);
        var failure = new DbUpdateException("Beklenmeyen veritabanı hatası");
        await using var scope = CreateServiceScope(saveFailure: failure);

        // Act
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => scope.Service.MarkAllAsReadAsync(owner.Id));

        // Assert
        Assert.Same(failure, exception);
        Assert.False((await LoadAsync(notification.Id)).IsRead);
    }

    [Fact]
    public async Task Operations_WithCanceledToken_ThrowOperationCanceled()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var notification = Note(owner.Id);
        await SeedAsync(notification);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var token = cancellation.Token;
        await using var scope = CreateServiceScope();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Service.GetNotificationsAsync(owner.Id, false, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Service.GetUnreadCountAsync(owner.Id, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Service.MarkAsReadAsync(owner.Id, notification.Id, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Service.MarkAsUnreadAsync(owner.Id, notification.Id, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Service.MarkAllAsReadAsync(owner.Id, token));
        Assert.False((await LoadAsync(notification.Id)).IsRead);
    }
}
