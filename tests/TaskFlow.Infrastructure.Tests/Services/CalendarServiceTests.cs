using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Common;
using TaskFlow.Application.Services;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Persistence.Repositories;
using TaskFlow.Infrastructure.Tests.TestDoubles;

namespace TaskFlow.Infrastructure.Tests.Services;

public class CalendarServiceTests : SqliteDatabaseTestBase
{
    private static readonly DateTime Start = new(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = new(2027, 4, 1, 0, 0, 0, DateTimeKind.Utc);

    private sealed class ServiceScope : IAsyncDisposable
    {
        public required TaskFlowDbContext Context { get; init; }
        public required CommandCountingInterceptor Commands { get; init; }
        public required CalendarService Service { get; init; }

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
        var service = new CalendarService(new WorkItemRepository(context), new ProjectRepository(context));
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

    private static WorkItem Due(Guid projectId, string title, DateTime? dueAtUtc) =>
        new(projectId, title, dueAtUtc: dueAtUtc);

    // Range boundaries

    [Fact]
    public async Task GetEventsAsync_IncludesStartAndExcludesEnd()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(
            Due(project.Id, "önce", Start.AddTicks(-1)),
            Due(project.Id, "başlangıç", Start),
            Due(project.Id, "ortada", Start.AddDays(10)),
            Due(project.Id, "son-tick", End.AddTicks(-1)),
            Due(project.Id, "bitiş", End),
            Due(project.Id, "sonra", End.AddDays(1)));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetEventsAsync(owner.Id, Start, End);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(["başlangıç", "ortada", "son-tick"], result.Value!.Select(e => e.Title));
    }

    [Fact]
    public async Task GetEventsAsync_ReturnsDtoWithProjectNameAndUtcDueDate()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync(projectName: "Pazarlama");
        var dueAtUtc = Start.AddDays(3).AddHours(14);
        var item = new WorkItem(project.Id, "Sunum", priority: WorkItemPriority.High, dueAtUtc: dueAtUtc);
        item.Start();
        await SeedAsync(item);
        await using var scope = CreateServiceScope();

        // Act
        var calendarEvent = (await scope.Service.GetEventsAsync(owner.Id, Start, End)).Value!.Single();

        // Assert
        Assert.Equal(item.Id, calendarEvent.WorkItemId);
        Assert.Equal(project.Id, calendarEvent.ProjectId);
        Assert.Equal("Pazarlama", calendarEvent.ProjectName);
        Assert.Equal("Sunum", calendarEvent.Title);
        Assert.Equal(WorkItemStatus.InProgress, calendarEvent.Status);
        Assert.Equal(WorkItemPriority.High, calendarEvent.Priority);
        Assert.Equal(dueAtUtc, calendarEvent.DueAtUtc);
        Assert.Equal(DateTimeKind.Utc, calendarEvent.DueAtUtc.Kind);
    }

    [Fact]
    public async Task GetEventsAsync_ExcludesWorkItemsWithoutDueDate()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(Due(project.Id, "tarihsiz", null), Due(project.Id, "tarihli", Start.AddDays(1)));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetEventsAsync(
            owner.Id,
            DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc),
            DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc));

        // Assert
        Assert.Equal(["tarihli"], result.Value!.Select(e => e.Title));
    }

    [Fact]
    public async Task GetEventsAsync_IncludesAllStatusesIncludingDone()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var todo = Due(project.Id, "todo", Start.AddDays(1));
        var inProgress = Due(project.Id, "progress", Start.AddDays(2));
        inProgress.Start();
        var done = Due(project.Id, "done", Start.AddDays(3));
        done.Complete();
        await SeedAsync(todo, inProgress, done);
        await using var scope = CreateServiceScope();

        // Act
        var events = (await scope.Service.GetEventsAsync(owner.Id, Start, End)).Value!;

        // Assert
        Assert.Equal(
            [WorkItemStatus.Todo, WorkItemStatus.InProgress, WorkItemStatus.Done],
            events.Select(e => e.Status));
    }

    [Fact]
    public async Task GetEventsAsync_OrdersByDueDateThenId()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var sameDue = Start.AddDays(5);
        var late = Due(project.Id, "geç", Start.AddDays(20));
        var tied = Enumerable.Range(0, 3).Select(i => Due(project.Id, $"eş-{i}", sameDue)).ToList();
        var early = Due(project.Id, "erken", Start.AddDays(1));
        await SeedAsync([late, .. Enumerable.Reverse(tied), early]);

        var expected = new[] { early.Id }
            .Concat(tied.Select(item => item.Id).Order())
            .Append(late.Id);

        await using var scope = CreateServiceScope();

        // Act
        var events = (await scope.Service.GetEventsAsync(owner.Id, Start, End)).Value!;

        // Assert
        Assert.Equal(expected, events.Select(e => e.WorkItemId));
    }

    // Ownership and project filter

    [Fact]
    public async Task GetEventsAsync_ReturnsOnlyOwnWorkItemsAcrossOwnProjects()
    {
        // Arrange
        var (owner, firstProject) = await SeedOwnerWithProjectAsync("owner@example.com", "Birinci");
        var secondProject = new Project(owner.Id, "İkinci");
        var (_, foreignProject) = await SeedOwnerWithProjectAsync("stranger@example.com", "Yabancı");
        await SeedAsync(
            secondProject,
            Due(firstProject.Id, "kendi-1", Start.AddDays(1)),
            Due(secondProject.Id, "kendi-2", Start.AddDays(2)),
            Due(foreignProject.Id, "yabancı", Start.AddDays(3)));
        await using var scope = CreateServiceScope();

        // Act
        var events = (await scope.Service.GetEventsAsync(owner.Id, Start, End)).Value!;

        // Assert
        Assert.Equal(["kendi-1", "kendi-2"], events.Select(e => e.Title));
        Assert.Equal(["Birinci", "İkinci"], events.Select(e => e.ProjectName));
    }

    [Fact]
    public async Task GetEventsAsync_UserWithoutWorkItems_ReturnsEmptyList()
    {
        // Arrange
        var (_, project) = await SeedOwnerWithProjectAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        await SeedAsync(Due(project.Id, "görev", Start.AddDays(1)));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetEventsAsync(stranger.Id, Start, End);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Empty(result.Value!);
    }

    [Fact]
    public async Task GetEventsAsync_WithOwnProjectFilter_ReturnsOnlyThatProject()
    {
        // Arrange
        var (owner, firstProject) = await SeedOwnerWithProjectAsync(projectName: "Birinci");
        var secondProject = new Project(owner.Id, "İkinci");
        await SeedAsync(
            secondProject,
            Due(firstProject.Id, "birinci-görev", Start.AddDays(1)),
            Due(secondProject.Id, "ikinci-görev", Start.AddDays(2)));
        await using var scope = CreateServiceScope();

        // Act
        var events = (await scope.Service.GetEventsAsync(owner.Id, Start, End, secondProject.Id)).Value!;

        // Assert
        Assert.Equal(["ikinci-görev"], events.Select(e => e.Title));
        Assert.All(events, e => Assert.Equal(secondProject.Id, e.ProjectId));
    }

    [Fact]
    public async Task GetEventsAsync_WithOtherUsersOrUnknownProjectFilter_ReturnsIdenticalNotFound()
    {
        // Arrange
        var (_, foreignProject) = await SeedOwnerWithProjectAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        await SeedAsync(Due(foreignProject.Id, "görev", Start.AddDays(1)));
        await using var scope = CreateServiceScope();

        // Act
        var foreign = await scope.Service.GetEventsAsync(stranger.Id, Start, End, foreignProject.Id);
        var unknown = await scope.Service.GetEventsAsync(stranger.Id, Start, End, Guid.CreateVersion7());

        // Assert
        Assert.Equal(ServiceResultStatus.NotFound, foreign.Status);
        Assert.Equal(unknown.Status, foreign.Status);
        Assert.Equal(unknown.ErrorMessage, foreign.ErrorMessage);
        Assert.Null(foreign.Value);
    }

    // Invalid input

    public static TheoryData<DateTime, DateTime> InvalidRanges => new()
    {
        { DateTime.SpecifyKind(Start, DateTimeKind.Unspecified), End },
        { Start, DateTime.SpecifyKind(End, DateTimeKind.Unspecified) },
        { Start.ToLocalTime(), End },
        { Start, End.ToLocalTime() },
        { Start, Start },
        { End, Start }
    };

    [Theory]
    [MemberData(nameof(InvalidRanges))]
    public async Task GetEventsAsync_WithInvalidRange_ReturnsInvalidInputWithoutQuerying(DateTime startUtc, DateTime endExclusiveUtc)
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(Due(project.Id, "görev", Start.AddDays(1)));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetEventsAsync(owner.Id, startUtc, endExclusiveUtc);

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Null(result.Value);
        Assert.Empty(scope.Commands.Commands);
    }

    [Fact]
    public async Task GetEventsAsync_WithEmptyIds_ReturnsInvalidInput()
    {
        // Arrange
        var (owner, _) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var emptyOwner = await scope.Service.GetEventsAsync(Guid.Empty, Start, End);
        var emptyProject = await scope.Service.GetEventsAsync(owner.Id, Start, End, Guid.Empty);

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyOwner.Status);
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyProject.Status);
    }

    // Query shape and read-only behavior

    [Fact]
    public async Task GetEventsAsync_UsesSingleFilteredQueryRegardlessOfProjectCount()
    {
        // Arrange: 5 proje × 3 görev; N+1 olsaydı proje başına ek sorgu görülürdü.
        var (owner, _) = await SeedOwnerWithProjectAsync();
        var projects = Enumerable.Range(0, 5).Select(i => new Project(owner.Id, $"P{i}")).ToList();
        var items = projects.SelectMany(p => Enumerable.Range(0, 3).Select(i => Due(p.Id, $"{p.Name}-{i}", Start.AddDays(i + 1))));
        await SeedAsync([.. projects, .. items]);
        await using var scope = CreateServiceScope();

        // Act
        var events = (await scope.Service.GetEventsAsync(owner.Id, Start, End)).Value!;

        // Assert
        Assert.Equal(15, events.Count);
        var command = Assert.Single(scope.Commands.Commands);
        Assert.Contains("JOIN", command, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"DueAtUtc\" >=", command);
        Assert.Contains("\"DueAtUtc\" <", command);
        Assert.Contains("ORDER BY", command, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetEventsAsync_WithProjectFilter_UsesOwnershipCheckPlusSingleQuery()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(Due(project.Id, "görev", Start.AddDays(1)));
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.GetEventsAsync(owner.Id, Start, End, project.Id);

        // Assert
        Assert.Equal(2, scope.Commands.Commands.Count);
    }

    [Fact]
    public async Task GetEventsAsync_DoesNotTrackWorkItemsOrCreateChanges()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(Due(project.Id, "görev", Start.AddDays(1)));
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.GetEventsAsync(owner.Id, Start, End);

        // Assert
        Assert.Empty(scope.Context.ChangeTracker.Entries<WorkItem>());
        Assert.False(scope.Context.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task GetEventsAsync_WithCanceledToken_ThrowsOperationCanceled()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await using var scope = CreateServiceScope();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.GetEventsAsync(owner.Id, Start, End, cancellationToken: cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.GetEventsAsync(owner.Id, Start, End, project.Id, cancellation.Token));
    }
}
