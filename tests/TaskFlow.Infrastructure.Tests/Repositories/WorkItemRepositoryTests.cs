using Microsoft.EntityFrameworkCore;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Infrastructure.Tests.Repositories;

public class WorkItemRepositoryTests : SqliteDatabaseTestBase
{
    private async Task<(UserAccount Owner, Project Project)> SeedOwnerWithProjectAsync(string email = "owner@example.com")
    {
        var owner = new UserAccount("Sahip", email, "hash");
        var project = new Project(owner.Id, "Proje");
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

    private static WorkItem CreateItem(Guid projectId, string title, WorkItemStatus status, int position)
    {
        var item = new WorkItem(projectId, title, position: position);
        item.ChangeStatus(status);
        return item;
    }

    [Fact]
    public async Task AddAsync_ThenSaveChanges_PersistsWorkItem()
    {
        // Arrange
        var (_, project) = await SeedOwnerWithProjectAsync();
        var item = new WorkItem(project.Id, "Yeni görev", priority: WorkItemPriority.High, position: 2);

        // Act
        await using (var scope = CreateScope())
        {
            await scope.WorkItems.AddAsync(item);
            await scope.UnitOfWork.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        var saved = await verifyContext.WorkItems.SingleAsync();
        Assert.Equal(item.Id, saved.Id);
        Assert.Equal(WorkItemPriority.High, saved.Priority);
        Assert.Equal(2, saved.Position);
    }

    [Fact]
    public async Task GetByIdAsync_OwnWorkItem_ReturnsTrackedEntity()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var item = new WorkItem(project.Id, "Görev");
        await SeedAsync(item);
        await using var scope = CreateScope();

        // Act
        var found = await scope.WorkItems.GetByIdAsync(owner.Id, item.Id);

        // Assert
        Assert.NotNull(found);
        Assert.Equal(item.Id, found.Id);
        Assert.Equal(EntityState.Unchanged, scope.Context.Entry(found).State);
    }

    [Fact]
    public async Task GetByIdAsync_OtherUsersWorkItem_ReturnsNull()
    {
        // Arrange
        var (_, project) = await SeedOwnerWithProjectAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var item = new WorkItem(project.Id, "Görev");
        await SeedAsync(item);
        await using var scope = CreateScope();

        // Act
        var found = await scope.WorkItems.GetByIdAsync(stranger.Id, item.Id);

        // Assert
        Assert.Null(found);
    }

    [Fact]
    public async Task GetByIdAsync_UnknownWorkItem_ReturnsNull()
    {
        // Arrange
        var (owner, _) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateScope();

        // Act
        var found = await scope.WorkItems.GetByIdAsync(owner.Id, Guid.CreateVersion7());

        // Assert
        Assert.Null(found);
    }

    [Fact]
    public async Task ListByProjectAsync_ReturnsKanbanOrderByStatusThenPosition()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var todo0 = CreateItem(project.Id, "todo-0", WorkItemStatus.Todo, 0);
        var todo1 = CreateItem(project.Id, "todo-1", WorkItemStatus.Todo, 1);
        var progress0 = CreateItem(project.Id, "progress-0", WorkItemStatus.InProgress, 0);
        var progress3 = CreateItem(project.Id, "progress-3", WorkItemStatus.InProgress, 3);
        var done0 = CreateItem(project.Id, "done-0", WorkItemStatus.Done, 0);

        // Karışık sırada eklenir.
        await SeedAsync(done0, progress3, todo1, progress0, todo0);
        await using var scope = CreateScope();

        // Act
        var items = await scope.WorkItems.ListByProjectAsync(owner.Id, project.Id);

        // Assert
        Assert.Equal(
            ["todo-0", "todo-1", "progress-0", "progress-3", "done-0"],
            items.Select(item => item.Title));
    }

    [Fact]
    public async Task ListByProjectAsync_WithEqualStatusAndPosition_OrdersById()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var items = Enumerable.Range(0, 5)
            .Select(i => CreateItem(project.Id, $"görev-{i}", WorkItemStatus.Todo, 0))
            .ToList();
        var expectedIds = items.Select(item => item.Id).Order().ToList();

        await SeedAsync([.. Enumerable.Reverse(items)]);
        await using var scope = CreateScope();

        // Act
        var result = await scope.WorkItems.ListByProjectAsync(owner.Id, project.Id);

        // Assert
        Assert.Equal(expectedIds, result.Select(item => item.Id));
    }

    [Fact]
    public async Task ListByProjectAsync_OtherUsersProject_ReturnsEmptyList()
    {
        // Arrange
        var (_, project) = await SeedOwnerWithProjectAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        await SeedAsync(new WorkItem(project.Id, "Görev"));
        await using var scope = CreateScope();

        // Act
        var items = await scope.WorkItems.ListByProjectAsync(stranger.Id, project.Id);

        // Assert
        Assert.Empty(items);
    }

    [Fact]
    public async Task ListByOwnerAsync_ReturnsWorkItemsFromAllOwnProjectsOnly()
    {
        // Arrange
        var (owner, firstProject) = await SeedOwnerWithProjectAsync("owner@example.com");
        var secondProject = new Project(owner.Id, "İkinci proje");
        var (_, foreignProject) = await SeedOwnerWithProjectAsync("stranger@example.com");
        var ownItem1 = new WorkItem(firstProject.Id, "Görev 1");
        var ownItem2 = new WorkItem(secondProject.Id, "Görev 2");
        var foreignItem = new WorkItem(foreignProject.Id, "Yabancı görev");
        await SeedAsync(secondProject, ownItem1, ownItem2, foreignItem);
        await using var scope = CreateScope();

        // Act
        var items = await scope.WorkItems.ListByOwnerAsync(owner.Id);

        // Assert
        Assert.Equal(
            new[] { ownItem1.Id, ownItem2.Id }.Order(),
            items.Select(item => item.Id).Order());
    }

    [Fact]
    public async Task ListByOwnerAsync_GroupsByProjectAndKeepsKanbanOrder()
    {
        // Arrange
        var (owner, firstProject) = await SeedOwnerWithProjectAsync();
        var secondProject = new Project(owner.Id, "İkinci proje");
        var a = CreateItem(firstProject.Id, "a-done", WorkItemStatus.Done, 0);
        var b = CreateItem(firstProject.Id, "a-todo", WorkItemStatus.Todo, 0);
        var c = CreateItem(secondProject.Id, "b-progress", WorkItemStatus.InProgress, 1);
        var d = CreateItem(secondProject.Id, "b-todo", WorkItemStatus.Todo, 5);
        await SeedAsync(secondProject, a, c, b, d);

        var expectedTitles = new[] { b, a, d, c }
            .OrderBy(item => item.ProjectId)
            .ThenBy(item => item.Status)
            .ThenBy(item => item.Position)
            .Select(item => item.Title);

        await using var scope = CreateScope();

        // Act
        var items = await scope.WorkItems.ListByOwnerAsync(owner.Id);

        // Assert
        Assert.Equal(expectedTitles, items.Select(item => item.Title));
    }

    [Fact]
    public async Task UpdateTrackedWorkItem_ThenSaveChanges_PersistsChanges()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var item = new WorkItem(project.Id, "Görev");
        await SeedAsync(item);

        // Act
        await using (var scope = CreateScope())
        {
            var tracked = await scope.WorkItems.GetByIdAsync(owner.Id, item.Id);
            tracked!.UpdateDetails("Güncel görev", "Açıklama", tracked.DueAtUtc);
            tracked.ChangePriority(WorkItemPriority.High);
            tracked.MoveTo(7);
            tracked.Complete();
            await scope.UnitOfWork.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        var saved = await verifyContext.WorkItems.SingleAsync();
        Assert.Equal("Güncel görev", saved.Title);
        Assert.Equal(WorkItemPriority.High, saved.Priority);
        Assert.Equal(7, saved.Position);
        Assert.Equal(WorkItemStatus.Done, saved.Status);
        Assert.NotNull(saved.CompletedAtUtc);
    }

    [Fact]
    public async Task Remove_ThenSaveChanges_DeletesWorkItemAndNullsNotificationLink()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var item = new WorkItem(project.Id, "Görev");
        var notification = new Notification(owner.Id, "Başlık", "Mesaj", NotificationType.DueSoon, item.Id);
        await SeedAsync(item, notification);

        // Act
        await using (var scope = CreateScope())
        {
            var tracked = await scope.WorkItems.GetByIdAsync(owner.Id, item.Id);
            scope.WorkItems.Remove(tracked!);
            await scope.UnitOfWork.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(0, await verifyContext.WorkItems.CountAsync());
        Assert.Null((await verifyContext.Notifications.SingleAsync()).WorkItemId);
    }
}
