using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Common;
using TaskFlow.Application.Services;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Persistence.Repositories;
using TaskFlow.Infrastructure.Tests.TestDoubles;

namespace TaskFlow.Infrastructure.Tests.Services;

public class DashboardServiceTests : SqliteDatabaseTestBase
{
    private static readonly DateTime Now = new(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    private readonly FixedTimeProvider _time = new(new DateTimeOffset(Now));

    private sealed class ServiceScope : IAsyncDisposable
    {
        public required TaskFlowDbContext Context { get; init; }
        public required CommandCountingInterceptor Commands { get; init; }
        public required DashboardService Service { get; init; }

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private ServiceScope CreateServiceScope()
    {
        var commands = new CommandCountingInterceptor();
        var options = new DbContextOptionsBuilder<TaskFlowDbContext>()
            .UseSqlite(Connection)
            .AddInterceptors(commands)
            .Options;
        var context = new TaskFlowDbContext(options);
        var service = new DashboardService(new DashboardReadRepository(context), new NotificationRepository(context), _time);
        return new ServiceScope { Context = context, Commands = commands, Service = service };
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

    private static WorkItem Item(
        Guid projectId,
        string title,
        WorkItemStatus status = WorkItemStatus.Todo,
        DateTime? dueAtUtc = null,
        WorkItemPriority priority = WorkItemPriority.Medium)
    {
        var item = new WorkItem(projectId, title, priority: priority, dueAtUtc: dueAtUtc);
        item.ChangeStatus(status);
        return item;
    }

    // Empty dashboard

    [Fact]
    public async Task GetSummaryAsync_UserWithoutData_ReturnsZeroesAndEmptyLists()
    {
        // Arrange
        var user = await SeedUserAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetSummaryAsync(user.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        var summary = result.Value!;
        Assert.Equal(0, summary.TotalProjects);
        Assert.Equal(0, summary.TotalWorkItems);
        Assert.Equal(0, summary.TodoCount);
        Assert.Equal(0, summary.InProgressCount);
        Assert.Equal(0, summary.DoneCount);
        Assert.Equal(0, summary.OverdueCount);
        Assert.Equal(0, summary.DueSoonCount);
        Assert.Equal(0, summary.CompletionRate);
        Assert.Equal(0, summary.UnreadNotificationCount);
        Assert.Empty(summary.ProjectProgress);
        Assert.Empty(summary.UpcomingWorkItems);
    }

    [Fact]
    public async Task GetSummaryAsync_ProjectsWithoutWorkItems_ReturnZeroRates()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var summary = (await scope.Service.GetSummaryAsync(owner.Id)).Value!;

        // Assert
        Assert.Equal(1, summary.TotalProjects);
        Assert.Equal(0, summary.TotalWorkItems);
        Assert.Equal(0, summary.CompletionRate);
        var progress = Assert.Single(summary.ProjectProgress);
        Assert.Equal(project.Id, progress.ProjectId);
        Assert.Equal(0, progress.TotalWorkItems);
        Assert.Equal(0, progress.DoneCount);
        Assert.Equal(0, progress.CompletionRate);
    }

    // Statistics

    [Fact]
    public async Task GetSummaryAsync_CountsStatusesAndCompletionRate()
    {
        // Arrange: 2 Todo, 1 InProgress, 3 Done → %50.
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(
            Item(project.Id, "t1"), Item(project.Id, "t2"),
            Item(project.Id, "p1", WorkItemStatus.InProgress),
            Item(project.Id, "d1", WorkItemStatus.Done), Item(project.Id, "d2", WorkItemStatus.Done), Item(project.Id, "d3", WorkItemStatus.Done));
        await using var scope = CreateServiceScope();

        // Act
        var summary = (await scope.Service.GetSummaryAsync(owner.Id)).Value!;

        // Assert
        Assert.Equal(6, summary.TotalWorkItems);
        Assert.Equal(2, summary.TodoCount);
        Assert.Equal(1, summary.InProgressCount);
        Assert.Equal(3, summary.DoneCount);
        Assert.Equal(50, summary.CompletionRate);
    }

    [Fact]
    public async Task GetSummaryAsync_CompletionRateIsNotRounded()
    {
        // Arrange: 1 / 3 * 100
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(Item(project.Id, "d", WorkItemStatus.Done), Item(project.Id, "t1"), Item(project.Id, "t2"));
        await using var scope = CreateServiceScope();

        // Act
        var summary = (await scope.Service.GetSummaryAsync(owner.Id)).Value!;

        // Assert
        Assert.Equal(100.0 / 3, summary.CompletionRate, precision: 10);
    }

    [Fact]
    public async Task GetSummaryAsync_IncludesOwnUnreadNotificationCount()
    {
        // Arrange
        var (owner, _) = await SeedOwnerWithProjectAsync("owner@example.com");
        var (stranger, _) = await SeedOwnerWithProjectAsync("stranger@example.com");
        var read = new Notification(owner.Id, "Okunmuş", "Mesaj", NotificationType.StatusChanged);
        read.MarkAsRead();
        await SeedAsync(
            new Notification(owner.Id, "A", "Mesaj", NotificationType.StatusChanged),
            new Notification(owner.Id, "B", "Mesaj", NotificationType.StatusChanged),
            read,
            new Notification(stranger.Id, "Yabancı", "Mesaj", NotificationType.StatusChanged));
        await using var scope = CreateServiceScope();

        // Act
        var summary = (await scope.Service.GetSummaryAsync(owner.Id)).Value!;

        // Assert
        Assert.Equal(2, summary.UnreadNotificationCount);
    }

    // Deadline boundaries

    [Fact]
    public async Task GetSummaryAsync_OverdueAndDueSoonRespectBoundariesAndExcludeDone()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(
            Item(project.Id, "dün", dueAtUtc: Now.AddDays(-1)),                                   // Overdue
            Item(project.Id, "tam şimdi", WorkItemStatus.InProgress, Now),                        // Overdue
            Item(project.Id, "bitti-geçmiş", WorkItemStatus.Done, Now.AddDays(-1)),               // hariç
            Item(project.Id, "bir tick sonra", dueAtUtc: Now.AddTicks(1)),                        // DueSoon
            Item(project.Id, "tam 24 saat", dueAtUtc: Now.AddHours(24)),                           // DueSoon
            Item(project.Id, "bitti-yakın", WorkItemStatus.Done, Now.AddHours(2)),                // hariç
            Item(project.Id, "24 saat + 1 tick", dueAtUtc: Now.AddHours(24).AddTicks(1)),          // hiçbiri
            Item(project.Id, "tarihsiz"));                                                         // hiçbiri
        await using var scope = CreateServiceScope();

        // Act
        var summary = (await scope.Service.GetSummaryAsync(owner.Id)).Value!;

        // Assert
        Assert.Equal(2, summary.OverdueCount);
        Assert.Equal(2, summary.DueSoonCount);
        Assert.Equal(8, summary.TotalWorkItems);
    }

    [Fact]
    public async Task GetSummaryAsync_UsesTimeProviderForNow()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(Item(project.Id, "görev", dueAtUtc: Now.AddHours(2)));

        // Act
        int dueSoonBefore, overdueAfter;
        await using (var scope = CreateServiceScope())
        {
            dueSoonBefore = (await scope.Service.GetSummaryAsync(owner.Id)).Value!.DueSoonCount;
        }
        _time.Advance(TimeSpan.FromHours(3));
        await using (var scope = CreateServiceScope())
        {
            overdueAfter = (await scope.Service.GetSummaryAsync(owner.Id)).Value!.OverdueCount;
        }

        // Assert
        Assert.Equal(1, dueSoonBefore);
        Assert.Equal(1, overdueAfter);
    }

    // Project progress

    [Fact]
    public async Task GetSummaryAsync_ProjectProgress_PerProjectCountsInCreationOrder()
    {
        // Arrange
        var (owner, first) = await SeedOwnerWithProjectAsync(projectName: "Birinci");
        var second = new Project(owner.Id, "İkinci");
        var empty = new Project(owner.Id, "Boş");
        await SeedAsync(
            second, empty,
            Item(first.Id, "a", WorkItemStatus.Done), Item(first.Id, "b"), Item(first.Id, "c"), Item(first.Id, "d", WorkItemStatus.Done),
            Item(second.Id, "e", WorkItemStatus.Done));

        var expectedOrder = new[] { first, second, empty }
            .OrderBy(p => p.CreatedAtUtc)
            .ThenBy(p => p.Id)
            .Select(p => p.Id);
        await using var scope = CreateServiceScope();

        // Act
        var summary = (await scope.Service.GetSummaryAsync(owner.Id)).Value!;

        // Assert
        Assert.Equal(3, summary.TotalProjects);
        Assert.Equal(expectedOrder, summary.ProjectProgress.Select(p => p.ProjectId));

        var firstProgress = summary.ProjectProgress.Single(p => p.ProjectId == first.Id);
        Assert.Equal("Birinci", firstProgress.ProjectName);
        Assert.Equal(4, firstProgress.TotalWorkItems);
        Assert.Equal(2, firstProgress.DoneCount);
        Assert.Equal(50, firstProgress.CompletionRate);

        var secondProgress = summary.ProjectProgress.Single(p => p.ProjectId == second.Id);
        Assert.Equal(1, secondProgress.TotalWorkItems);
        Assert.Equal(100, secondProgress.CompletionRate);

        var emptyProgress = summary.ProjectProgress.Single(p => p.ProjectId == empty.Id);
        Assert.Equal(0, emptyProgress.TotalWorkItems);
        Assert.Equal(0, emptyProgress.CompletionRate);

        Assert.Equal(5, summary.TotalWorkItems);
        Assert.Equal(60, summary.CompletionRate);
    }

    // Upcoming work items

    [Fact]
    public async Task GetSummaryAsync_UpcomingWorkItems_WindowBoundariesAndExclusions()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync(projectName: "Pazarlama");
        var nextTick = Item(project.Id, "bir tick sonra", dueAtUtc: Now.AddTicks(1), priority: WorkItemPriority.High);
        var sevenDays = Item(project.Id, "tam 7 gün", WorkItemStatus.InProgress, Now.AddDays(7));
        await SeedAsync(
            Item(project.Id, "tam şimdi (gecikmiş)", dueAtUtc: Now),
            Item(project.Id, "dün", dueAtUtc: Now.AddDays(-1)),
            nextTick,
            sevenDays,
            Item(project.Id, "7 gün + 1 tick", dueAtUtc: Now.AddDays(7).AddTicks(1)),
            Item(project.Id, "bitti", WorkItemStatus.Done, Now.AddDays(1)),
            Item(project.Id, "tarihsiz"));
        await using var scope = CreateServiceScope();

        // Act
        var upcoming = (await scope.Service.GetSummaryAsync(owner.Id)).Value!.UpcomingWorkItems;

        // Assert
        Assert.Equal([nextTick.Id, sevenDays.Id], upcoming.Select(u => u.WorkItemId));
        var first = upcoming[0];
        Assert.Equal(project.Id, first.ProjectId);
        Assert.Equal("Pazarlama", first.ProjectName);
        Assert.Equal("bir tick sonra", first.Title);
        Assert.Equal(WorkItemStatus.Todo, first.Status);
        Assert.Equal(WorkItemPriority.High, first.Priority);
        Assert.Equal(Now.AddTicks(1), first.DueAtUtc);
        Assert.Equal(DateTimeKind.Utc, first.DueAtUtc.Kind);
    }

    [Fact]
    public async Task GetSummaryAsync_UpcomingWorkItems_ReturnsNearestFiveOrderedByDueThenId()
    {
        // Arrange: 7 aday; iki tanesi aynı teslim tarihine sahip.
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var sameDue = Now.AddDays(2);
        var items = new List<WorkItem>
        {
            Item(project.Id, "6 gün", dueAtUtc: Now.AddDays(6)),
            Item(project.Id, "1 gün", dueAtUtc: Now.AddDays(1)),
            Item(project.Id, "eş-1", dueAtUtc: sameDue),
            Item(project.Id, "5 gün", dueAtUtc: Now.AddDays(5)),
            Item(project.Id, "eş-2", dueAtUtc: sameDue),
            Item(project.Id, "3 saat", dueAtUtc: Now.AddHours(3)),
            Item(project.Id, "4 gün", dueAtUtc: Now.AddDays(4))
        };
        await SeedAsync([.. items]);

        var expected = items
            .OrderBy(i => i.DueAtUtc)
            .ThenBy(i => i.Id)
            .Take(5)
            .Select(i => i.Id);
        await using var scope = CreateServiceScope();

        // Act
        var upcoming = (await scope.Service.GetSummaryAsync(owner.Id)).Value!.UpcomingWorkItems;

        // Assert
        Assert.Equal(5, upcoming.Count);
        Assert.Equal(expected, upcoming.Select(u => u.WorkItemId));
        Assert.DoesNotContain(upcoming, u => u.Title == "6 gün");
    }

    // Ownership

    [Fact]
    public async Task GetSummaryAsync_IgnoresOtherUsersProjectsWorkItemsAndNotifications()
    {
        // Arrange
        var (owner, ownProject) = await SeedOwnerWithProjectAsync("owner@example.com", "Kendi");
        var (stranger, foreignProject) = await SeedOwnerWithProjectAsync("stranger@example.com", "Yabancı");
        await SeedAsync(
            Item(ownProject.Id, "kendi", dueAtUtc: Now.AddHours(1)),
            Item(foreignProject.Id, "yabancı-gecikmiş", dueAtUtc: Now.AddDays(-1)),
            Item(foreignProject.Id, "yabancı-yakın", dueAtUtc: Now.AddHours(2)),
            Item(foreignProject.Id, "yabancı-bitti", WorkItemStatus.Done),
            new Notification(stranger.Id, "Yabancı", "Mesaj", NotificationType.StatusChanged));
        await using var scope = CreateServiceScope();

        // Act
        var summary = (await scope.Service.GetSummaryAsync(owner.Id)).Value!;

        // Assert
        Assert.Equal(1, summary.TotalProjects);
        Assert.Equal(1, summary.TotalWorkItems);
        Assert.Equal(0, summary.DoneCount);
        Assert.Equal(0, summary.OverdueCount);
        Assert.Equal(1, summary.DueSoonCount);
        Assert.Equal(0, summary.UnreadNotificationCount);
        Assert.Equal("Kendi", Assert.Single(summary.ProjectProgress).ProjectName);
        Assert.Equal("kendi", Assert.Single(summary.UpcomingWorkItems).Title);
    }

    [Fact]
    public async Task GetSummaryAsync_WithEmptyOwnerId_ReturnsInvalidInputWithoutQuerying()
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetSummaryAsync(Guid.Empty);

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, result.Status);
        Assert.Null(result.Value);
        Assert.Empty(scope.Commands.Commands);
    }

    // Query efficiency

    [Fact]
    public async Task GetSummaryAsync_UsesFourQueriesRegardlessOfProjectCountAndTracksNothing()
    {
        // Arrange: 6 proje × 4 görev + bildirimler.
        var (owner, _) = await SeedOwnerWithProjectAsync();
        var projects = Enumerable.Range(0, 6).Select(i => new Project(owner.Id, $"P{i}")).ToList();
        var items = projects.SelectMany(p => new[]
        {
            Item(p.Id, $"{p.Name}-todo", dueAtUtc: Now.AddHours(5)),
            Item(p.Id, $"{p.Name}-progress", WorkItemStatus.InProgress, Now.AddDays(-1)),
            Item(p.Id, $"{p.Name}-done", WorkItemStatus.Done),
            Item(p.Id, $"{p.Name}-later", dueAtUtc: Now.AddDays(3))
        });
        await SeedAsync([.. projects, .. items, new Notification(owner.Id, "B", "M", NotificationType.StatusChanged)]);
        await using var scope = CreateServiceScope();

        // Act
        var summary = (await scope.Service.GetSummaryAsync(owner.Id)).Value!;

        // Assert
        Assert.Equal(7, summary.TotalProjects);
        Assert.Equal(24, summary.TotalWorkItems);
        Assert.Equal(6, summary.OverdueCount);
        Assert.Equal(6, summary.DueSoonCount);
        Assert.Equal(5, summary.UpcomingWorkItems.Count);
        Assert.Equal(1, summary.UnreadNotificationCount);

        Assert.Equal(4, scope.Commands.Commands.Count);
        Assert.All(scope.Commands.Commands, command => Assert.StartsWith("SELECT", command.TrimStart()));
        Assert.Contains(scope.Commands.Commands, command => command.Contains("COUNT(*)", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(scope.Commands.Commands, command => command.Contains("LIMIT", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(scope.Context.ChangeTracker.Entries());
    }

    [Fact]
    public async Task GetSummaryAsync_WithCanceledToken_ThrowsOperationCanceled()
    {
        // Arrange
        var (owner, _) = await SeedOwnerWithProjectAsync();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await using var scope = CreateServiceScope();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.GetSummaryAsync(owner.Id, cancellation.Token));
    }
}
