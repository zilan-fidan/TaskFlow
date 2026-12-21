using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Common;
using TaskFlow.Application.Exceptions;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Application.Services;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Persistence.Repositories;
using TaskFlow.Infrastructure.Tests.TestDoubles;

namespace TaskFlow.Infrastructure.Tests.Services;

public class DeadlineReminderServiceTests : SqliteDatabaseTestBase
{
    private static readonly DateTime Now = new(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    private readonly FixedTimeProvider _time = new(new DateTimeOffset(Now));

    /// <summary>Hatırlatma anahtarı sorgusunu "hiç yok" döndürerek eşzamanlı bir üretimin bayat okumasını taklit eder.</summary>
    private sealed class StaleReminderKeysRepository(INotificationRepository inner) : INotificationRepository
    {
        public Task<Notification?> GetByIdAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken = default) =>
            inner.GetByIdAsync(userId, notificationId, cancellationToken);

        public Task<IReadOnlyList<Notification>> ListByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            inner.ListByUserAsync(userId, cancellationToken);

        public Task<IReadOnlyList<Notification>> ListUnreadByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            inner.ListUnreadByUserAsync(userId, cancellationToken);

        public Task<int> CountUnreadAsync(Guid userId, CancellationToken cancellationToken = default) =>
            inner.CountUnreadAsync(userId, cancellationToken);

        public Task<IReadOnlyList<DeadlineReminderKey>> ListDeadlineReminderKeysAsync(
            Guid userId,
            IReadOnlyCollection<Guid> workItemIds,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DeadlineReminderKey>>([]);

        public Task AddAsync(Notification notification, CancellationToken cancellationToken = default) =>
            inner.AddAsync(notification, cancellationToken);

        public void Remove(Notification notification) => inner.Remove(notification);
    }

    private sealed class ServiceScope : IAsyncDisposable
    {
        public required TaskFlowDbContext Context { get; init; }
        public required TrackingUnitOfWork UnitOfWork { get; init; }
        public required CommandCountingInterceptor Commands { get; init; }
        public required DeadlineReminderService Service { get; init; }

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private ServiceScope CreateServiceScope(Exception? saveFailure = null, bool staleReminderKeys = false)
    {
        var commands = new CommandCountingInterceptor();
        var options = new DbContextOptionsBuilder<TaskFlowDbContext>()
            .UseSqlite(Connection)
            .AddInterceptors(commands)
            .Options;
        var context = new TaskFlowDbContext(options);
        var unitOfWork = new TrackingUnitOfWork(new EfUnitOfWork(context)) { FailWith = saveFailure };
        INotificationRepository notifications = new NotificationRepository(context);
        if (staleReminderKeys)
        {
            notifications = new StaleReminderKeysRepository(notifications);
        }

        var service = new DeadlineReminderService(new WorkItemRepository(context), notifications, unitOfWork, _time);
        return new ServiceScope { Context = context, UnitOfWork = unitOfWork, Commands = commands, Service = service };
    }

    private async Task<(UserAccount Owner, Project Project)> SeedOwnerWithProjectAsync(
        string email = "owner@example.com",
        string projectName = "Proje")
    {
        var owner = new UserAccount("Sahip", email, "hash");
        var project = new Project(owner.Id, projectName);
        await using var context = CreateContext();
        context.AddRange(owner, project);
        await context.SaveChangesAsync();
        return (owner, project);
    }

    private async Task SeedAsync(params object[] entities)
    {
        await using var context = CreateContext();
        context.AddRange(entities);
        await context.SaveChangesAsync();
    }

    private static WorkItem Item(Guid projectId, string title, DateTime? dueAtUtc, WorkItemStatus status = WorkItemStatus.Todo)
    {
        var item = new WorkItem(projectId, title, dueAtUtc: dueAtUtc);
        item.ChangeStatus(status);
        return item;
    }

    private async Task<int> GenerateAsync(Guid ownerId)
    {
        await using var scope = CreateServiceScope();
        var result = await scope.Service.GenerateAsync(ownerId);
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        return result.Value;
    }

    private async Task<List<Notification>> ReadNotificationsAsync()
    {
        await using var context = CreateContext();
        return await context.Notifications.ToListAsync();
    }

    // Classification and window boundaries

    [Fact]
    public async Task GenerateAsync_ClassifiesByDueDateAroundNowAndTwentyFourHourWindow()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var overdueHourAgo = Item(project.Id, "bir saat önce", Now.AddHours(-1));
        var overdueExactlyNow = Item(project.Id, "tam şimdi", Now);
        var dueSoonNextTick = Item(project.Id, "bir tick sonra", Now.AddTicks(1));
        var dueSoonWindowEnd = Item(project.Id, "tam 24 saat", Now.AddHours(24));
        var beyondWindow = Item(project.Id, "24 saat + 1 tick", Now.AddHours(24).AddTicks(1));
        var noDueDate = Item(project.Id, "tarihsiz", null);
        await SeedAsync(overdueHourAgo, overdueExactlyNow, dueSoonNextTick, dueSoonWindowEnd, beyondWindow, noDueDate);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GenerateAsync(owner.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(4, result.Value);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);

        var byWorkItem = (await ReadNotificationsAsync()).ToDictionary(n => n.WorkItemId!.Value);
        Assert.Equal(NotificationType.Overdue, byWorkItem[overdueHourAgo.Id].Type);
        Assert.Equal(NotificationType.Overdue, byWorkItem[overdueExactlyNow.Id].Type);
        Assert.Equal(NotificationType.DueSoon, byWorkItem[dueSoonNextTick.Id].Type);
        Assert.Equal(NotificationType.DueSoon, byWorkItem[dueSoonWindowEnd.Id].Type);
        Assert.False(byWorkItem.ContainsKey(beyondWindow.Id));
        Assert.False(byWorkItem.ContainsKey(noDueDate.Id));
    }

    [Fact]
    public async Task GenerateAsync_CreatesUnreadReminderWithTurkishTextAndUtcDueDate()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync(projectName: "Pazarlama");
        var dueSoon = Item(project.Id, "Sunum", Now.AddHours(3));
        var overdue = Item(project.Id, "Rapor", Now.AddDays(-2));
        await SeedAsync(dueSoon, overdue);

        // Act
        await GenerateAsync(owner.Id);

        // Assert
        var notifications = (await ReadNotificationsAsync()).ToDictionary(n => n.WorkItemId!.Value);
        var soon = notifications[dueSoon.Id];
        Assert.Equal(owner.Id, soon.UserId);
        Assert.Equal(dueSoon.DueAtUtc, soon.ReminderDueAtUtc);
        Assert.Equal(DateTimeKind.Utc, soon.ReminderDueAtUtc!.Value.Kind);
        Assert.False(soon.IsRead);
        Assert.Equal("Görevin teslim tarihi yaklaşıyor", soon.Title);
        Assert.Equal("\"Sunum\" görevinin (Pazarlama) teslim tarihi 10.03.2027 15:00 UTC.", soon.Message);

        var late = notifications[overdue.Id];
        Assert.Equal("Görevin teslim tarihi geçti", late.Title);
        Assert.Equal("\"Rapor\" görevinin (Pazarlama) teslim tarihi 08.03.2027 12:00 UTC idi.", late.Message);
    }

    [Fact]
    public async Task GenerateAsync_ExcludesDoneWorkItemsButIncludesInProgress()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var done = Item(project.Id, "bitti", Now.AddHours(-5), WorkItemStatus.Done);
        var inProgress = Item(project.Id, "sürüyor", Now.AddHours(-5), WorkItemStatus.InProgress);
        await SeedAsync(done, inProgress);

        // Act
        var created = await GenerateAsync(owner.Id);

        // Assert
        Assert.Equal(1, created);
        Assert.Equal(inProgress.Id, (await ReadNotificationsAsync()).Single().WorkItemId);
    }

    // Duplicates and due date changes

    [Fact]
    public async Task GenerateAsync_SecondRun_CreatesNothingAndDoesNotSave()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(Item(project.Id, "yakında", Now.AddHours(2)), Item(project.Id, "gecikti", Now.AddHours(-2)));
        Assert.Equal(2, await GenerateAsync(owner.Id));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GenerateAsync(owner.Id);

        // Assert
        Assert.Equal(0, result.Value);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        Assert.False(scope.Context.ChangeTracker.HasChanges());
        Assert.Equal(2, (await ReadNotificationsAsync()).Count);
    }

    [Fact]
    public async Task GenerateAsync_WhenDueSoonItemBecomesOverdue_AddsOverdueOnce()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var item = Item(project.Id, "görev", Now.AddHours(1));
        await SeedAsync(item);
        Assert.Equal(1, await GenerateAsync(owner.Id));

        // Act
        _time.Advance(TimeSpan.FromHours(2));
        var afterDue = await GenerateAsync(owner.Id);
        var again = await GenerateAsync(owner.Id);

        // Assert
        Assert.Equal(1, afterDue);
        Assert.Equal(0, again);
        Assert.Equal(
            [NotificationType.DueSoon, NotificationType.Overdue],
            (await ReadNotificationsAsync()).Select(n => n.Type).Order());
    }

    [Fact]
    public async Task GenerateAsync_AfterDueDateChange_CreatesReminderForNewDate()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var item = Item(project.Id, "görev", Now.AddHours(1));
        await SeedAsync(item);
        Assert.Equal(1, await GenerateAsync(owner.Id));

        var newDue = Now.AddHours(5);
        await using (var context = CreateContext())
        {
            var tracked = await context.WorkItems.SingleAsync();
            tracked.ChangeDueDate(newDue);
            await context.SaveChangesAsync();
        }

        // Act
        var created = await GenerateAsync(owner.Id);

        // Assert
        Assert.Equal(1, created);
        var reminders = await ReadNotificationsAsync();
        Assert.Equal(2, reminders.Count);
        Assert.All(reminders, n => Assert.Equal(NotificationType.DueSoon, n.Type));
        Assert.Equal(
            new[] { Now.AddHours(1), newDue },
            reminders.Select(n => n.ReminderDueAtUtc!.Value).Order());
    }

    [Fact]
    public async Task GenerateAsync_WhenDueDateMovedBackToEarlierDate_DoesNotRepeatOldReminder()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var originalDue = Now.AddHours(1);
        await SeedAsync(Item(project.Id, "görev", originalDue));
        await GenerateAsync(owner.Id);

        await using (var context = CreateContext())
        {
            var tracked = await context.WorkItems.SingleAsync();
            tracked.ChangeDueDate(Now.AddHours(30));
            await context.SaveChangesAsync();
        }
        Assert.Equal(0, await GenerateAsync(owner.Id));

        await using (var context = CreateContext())
        {
            var tracked = await context.WorkItems.SingleAsync();
            tracked.ChangeDueDate(originalDue);
            await context.SaveChangesAsync();
        }

        // Act
        var created = await GenerateAsync(owner.Id);

        // Assert
        Assert.Equal(0, created);
        Assert.Single(await ReadNotificationsAsync());
    }

    [Fact]
    public async Task GenerateAsync_KeepsExistingRemindersReadStateUntouched()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(Item(project.Id, "görev", Now.AddHours(1)));
        await GenerateAsync(owner.Id);
        await using (var context = CreateContext())
        {
            (await context.Notifications.SingleAsync()).MarkAsRead();
            await context.SaveChangesAsync();
        }

        // Act
        await GenerateAsync(owner.Id);

        // Assert
        Assert.True((await ReadNotificationsAsync()).Single().IsRead);
    }

    // Ownership

    [Fact]
    public async Task GenerateAsync_OnlyEvaluatesOwnWorkItemsAndLeavesOthersUntouched()
    {
        // Arrange
        var (owner, ownProject) = await SeedOwnerWithProjectAsync("owner@example.com");
        var (stranger, foreignProject) = await SeedOwnerWithProjectAsync("stranger@example.com");
        var ownItem = Item(ownProject.Id, "kendi", Now.AddHours(1));
        var foreignItem = Item(foreignProject.Id, "yabancı", Now.AddHours(1));
        var strangerNote = new Notification(stranger.Id, "Durum", "Mesaj", NotificationType.StatusChanged);
        await SeedAsync(ownItem, foreignItem, strangerNote);

        // Act
        var created = await GenerateAsync(owner.Id);

        // Assert
        Assert.Equal(1, created);
        var notifications = await ReadNotificationsAsync();
        var ownReminder = Assert.Single(notifications, n => n.UserId == owner.Id);
        Assert.Equal(ownItem.Id, ownReminder.WorkItemId);
        var strangerNotifications = notifications.Where(n => n.UserId == stranger.Id).ToList();
        Assert.Equal(strangerNote.Id, Assert.Single(strangerNotifications).Id);
    }

    [Fact]
    public async Task GenerateAsync_ForEachUser_IsIndependent()
    {
        // Arrange
        var (owner, ownProject) = await SeedOwnerWithProjectAsync("owner@example.com");
        var (stranger, foreignProject) = await SeedOwnerWithProjectAsync("stranger@example.com");
        await SeedAsync(Item(ownProject.Id, "kendi", Now.AddHours(1)), Item(foreignProject.Id, "yabancı", Now.AddHours(-1)));

        // Act
        var ownerCreated = await GenerateAsync(owner.Id);
        var strangerCreated = await GenerateAsync(stranger.Id);

        // Assert
        Assert.Equal(1, ownerCreated);
        Assert.Equal(1, strangerCreated);
        var notifications = await ReadNotificationsAsync();
        Assert.Equal(NotificationType.DueSoon, notifications.Single(n => n.UserId == owner.Id).Type);
        Assert.Equal(NotificationType.Overdue, notifications.Single(n => n.UserId == stranger.Id).Type);
    }

    [Fact]
    public async Task GenerateAsync_UserWithoutCandidates_ReturnsZeroWithoutSaving()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(Item(project.Id, "uzak", Now.AddDays(3)), Item(project.Id, "tarihsiz", null));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GenerateAsync(owner.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(0, result.Value);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        Assert.Single(scope.Commands.Commands);
    }

    [Fact]
    public async Task GenerateAsync_WithEmptyOwnerId_ReturnsInvalidInput()
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GenerateAsync(Guid.Empty);

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, result.Status);
        Assert.Empty(scope.Commands.Commands);
    }

    // Query shape

    [Fact]
    public async Task GenerateAsync_UsesTwoQueriesRegardlessOfWorkItemCount()
    {
        // Arrange: 4 proje × 5 görev; tümü için hatırlatma zaten var.
        var (owner, _) = await SeedOwnerWithProjectAsync();
        var projects = Enumerable.Range(0, 4).Select(i => new Project(owner.Id, $"P{i}")).ToList();
        var items = projects.SelectMany(p => Enumerable.Range(0, 5).Select(i => Item(p.Id, $"{p.Name}-{i}", Now.AddHours(i + 1)))).ToList();
        await SeedAsync([.. projects, .. items]);
        Assert.Equal(20, await GenerateAsync(owner.Id));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GenerateAsync(owner.Id);

        // Assert
        Assert.Equal(0, result.Value);
        Assert.Equal(2, scope.Commands.Commands.Count);
    }

    // Concurrency and errors

    [Fact]
    public async Task GenerateAsync_WhenConcurrentRunAlreadySavedReminder_UniqueIndexPreventsDuplicate()
    {
        // Arrange: ilk üretim kaydetti; ikinci üretim anahtarları bayat (boş) okumuş gibi davranır.
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(Item(project.Id, "görev", Now.AddHours(1)));
        Assert.Equal(1, await GenerateAsync(owner.Id));

        // Act
        await using (var scope = CreateServiceScope(staleReminderKeys: true))
        {
            await Assert.ThrowsAsync<DuplicateDeadlineReminderException>(() => scope.Service.GenerateAsync(owner.Id));
        }

        // Assert
        Assert.Single(await ReadNotificationsAsync());
    }

    [Fact]
    public async Task GenerateAsync_WhenSaveFailsUnexpectedly_PropagatesException()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(Item(project.Id, "görev", Now.AddHours(1)));
        var failure = new DbUpdateException("Beklenmeyen veritabanı hatası");
        await using var scope = CreateServiceScope(saveFailure: failure);

        // Act
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => scope.Service.GenerateAsync(owner.Id));

        // Assert
        Assert.Same(failure, exception);
        Assert.Empty(await ReadNotificationsAsync());
    }

    [Fact]
    public async Task GenerateAsync_WithCanceledToken_ThrowsAndSavesNothing()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(Item(project.Id, "görev", Now.AddHours(1)));
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await using var scope = CreateServiceScope();

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Service.GenerateAsync(owner.Id, cancellation.Token));

        // Assert
        Assert.Empty(await ReadNotificationsAsync());
    }
}
