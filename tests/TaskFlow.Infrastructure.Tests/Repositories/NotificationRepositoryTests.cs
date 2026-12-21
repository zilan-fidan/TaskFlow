using Microsoft.EntityFrameworkCore;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Infrastructure.Tests.Repositories;

public class NotificationRepositoryTests : SqliteDatabaseTestBase
{
    private static Notification CreateNotification(Guid userId, string title = "Başlık") =>
        new(userId, title, "Mesaj", NotificationType.DueSoon);

    private async Task SeedAsync(params Notification[] notifications)
    {
        await using var context = CreateContext();
        context.Notifications.AddRange(notifications);
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task AddAsync_ThenSaveChanges_PersistsNotification()
    {
        // Arrange
        var user = await SeedUserAsync();
        var notification = CreateNotification(user.Id);

        // Act
        await using (var scope = CreateScope())
        {
            await scope.Notifications.AddAsync(notification);
            await scope.UnitOfWork.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(notification.Id, (await verifyContext.Notifications.SingleAsync()).Id);
    }

    [Fact]
    public async Task GetByIdAsync_OwnNotification_ReturnsTrackedEntity()
    {
        // Arrange
        var user = await SeedUserAsync();
        var notification = CreateNotification(user.Id);
        await SeedAsync(notification);
        await using var scope = CreateScope();

        // Act
        var found = await scope.Notifications.GetByIdAsync(user.Id, notification.Id);

        // Assert
        Assert.NotNull(found);
        Assert.Equal(EntityState.Unchanged, scope.Context.Entry(found).State);
    }

    [Fact]
    public async Task GetByIdAsync_OtherUsersNotification_ReturnsNull()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var notification = CreateNotification(owner.Id);
        await SeedAsync(notification);
        await using var scope = CreateScope();

        // Act
        var found = await scope.Notifications.GetByIdAsync(stranger.Id, notification.Id);

        // Assert
        Assert.Null(found);
    }

    [Fact]
    public async Task GetByIdAsync_UnknownNotification_ReturnsNull()
    {
        // Arrange
        var user = await SeedUserAsync();
        await using var scope = CreateScope();

        // Act
        var found = await scope.Notifications.GetByIdAsync(user.Id, Guid.CreateVersion7());

        // Assert
        Assert.Null(found);
    }

    [Fact]
    public async Task ListByUserAsync_ReturnsOnlyOwnNotificationsNewestFirst()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var own = Enumerable.Range(0, 4).Select(i => CreateNotification(owner.Id, $"Bildirim {i}")).ToList();
        var foreign = CreateNotification(stranger.Id, "Yabancı");
        await SeedAsync([.. own, foreign]);

        var expectedIds = own
            .OrderByDescending(notification => notification.CreatedAtUtc)
            .ThenByDescending(notification => notification.Id)
            .Select(notification => notification.Id)
            .ToList();

        await using var scope = CreateScope();

        // Act
        var notifications = await scope.Notifications.ListByUserAsync(owner.Id);

        // Assert
        Assert.Equal(expectedIds, notifications.Select(notification => notification.Id));
    }

    [Fact]
    public async Task ListByUserAsync_UserWithoutNotifications_ReturnsEmptyList()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        await SeedAsync(CreateNotification(owner.Id));
        await using var scope = CreateScope();

        // Act
        var notifications = await scope.Notifications.ListByUserAsync(stranger.Id);

        // Assert
        Assert.Empty(notifications);
    }

    [Fact]
    public async Task MarkTrackedNotificationAsRead_ThenSaveChanges_PersistsReadAtUtc()
    {
        // Arrange
        var user = await SeedUserAsync();
        var notification = CreateNotification(user.Id);
        await SeedAsync(notification);

        // Act
        await using (var scope = CreateScope())
        {
            var tracked = await scope.Notifications.GetByIdAsync(user.Id, notification.Id);
            tracked!.MarkAsRead();
            await scope.UnitOfWork.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.True((await verifyContext.Notifications.SingleAsync()).IsRead);
    }

    [Fact]
    public async Task Remove_ThenSaveChanges_DeletesNotification()
    {
        // Arrange
        var user = await SeedUserAsync();
        var notification = CreateNotification(user.Id);
        await SeedAsync(notification);

        // Act
        await using (var scope = CreateScope())
        {
            var tracked = await scope.Notifications.GetByIdAsync(user.Id, notification.Id);
            scope.Notifications.Remove(tracked!);
            await scope.UnitOfWork.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(0, await verifyContext.Notifications.CountAsync());
    }

    [Fact]
    public async Task ListUnreadByUserAsync_ReturnsOnlyOwnUnreadNewestFirstAndTracked()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var unread = Enumerable.Range(0, 3).Select(i => CreateNotification(owner.Id, $"Okunmamış {i}")).ToList();
        var read = CreateNotification(owner.Id, "Okunmuş");
        read.MarkAsRead();
        await SeedAsync([.. unread, read, CreateNotification(stranger.Id, "Yabancı")]);

        var expectedIds = unread
            .OrderByDescending(n => n.CreatedAtUtc)
            .ThenByDescending(n => n.Id)
            .Select(n => n.Id);
        await using var scope = CreateScope();

        // Act
        var result = await scope.Notifications.ListUnreadByUserAsync(owner.Id);

        // Assert
        Assert.Equal(expectedIds, result.Select(n => n.Id));
        Assert.All(result, n => Assert.Equal(EntityState.Unchanged, scope.Context.Entry(n).State));
    }

    [Fact]
    public async Task CountUnreadAsync_CountsOnlyOwnUnreadInSingleQuery()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var read = CreateNotification(owner.Id);
        read.MarkAsRead();
        await SeedAsync(CreateNotification(owner.Id), CreateNotification(owner.Id), read, CreateNotification(stranger.Id));
        await using var scope = CreateScope();

        // Act
        var ownerCount = await scope.Notifications.CountUnreadAsync(owner.Id);
        var unknownCount = await scope.Notifications.CountUnreadAsync(Guid.CreateVersion7());

        // Assert
        Assert.Equal(2, ownerCount);
        Assert.Equal(0, unknownCount);
        Assert.Empty(scope.Context.ChangeTracker.Entries());
    }
}
