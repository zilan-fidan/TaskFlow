using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.WorkItems;
using TaskFlow.Application.Services;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Persistence.Repositories;
using TaskFlow.Infrastructure.Tests.TestDoubles;

namespace TaskFlow.Infrastructure.Tests.Services;

public class WorkItemServiceTests : SqliteDatabaseTestBase
{
    private static readonly DateTime DueAtUtc = new(2027, 3, 10, 9, 30, 0, DateTimeKind.Utc);

    private sealed class ServiceScope : IAsyncDisposable
    {
        public required TaskFlowDbContext Context { get; init; }
        public required TrackingUnitOfWork UnitOfWork { get; init; }
        public required WorkItemService Service { get; init; }

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private ServiceScope CreateServiceScope(Exception? saveFailure = null)
    {
        var context = CreateContext();
        var unitOfWork = new TrackingUnitOfWork(new EfUnitOfWork(context)) { FailWith = saveFailure };
        var service = new WorkItemService(new WorkItemRepository(context), new ProjectRepository(context), unitOfWork);
        return new ServiceScope { Context = context, UnitOfWork = unitOfWork, Service = service };
    }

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

    private static CreateWorkItemRequest Create(
        Guid projectId,
        string title = "Görev",
        string? description = "Açıklama",
        WorkItemPriority priority = WorkItemPriority.Medium,
        DateTime? dueAtUtc = null) =>
        new() { ProjectId = projectId, Title = title, Description = description, Priority = priority, DueAtUtc = dueAtUtc };

    private static UpdateWorkItemRequest Update(
        string title = "Güncel görev",
        string? description = "Güncel açıklama",
        WorkItemPriority priority = WorkItemPriority.High,
        DateTime? dueAtUtc = null) =>
        new() { Title = title, Description = description, Priority = priority, DueAtUtc = dueAtUtc };

    private async Task<WorkItemDto> CreateWorkItemAsync(Guid ownerId, Guid projectId, string title = "Görev")
    {
        await using var scope = CreateServiceScope();
        var result = await scope.Service.CreateWorkItemAsync(ownerId, Create(projectId, title, dueAtUtc: DueAtUtc));
        Assert.True(result.IsSuccess);
        return result.Value!;
    }

    private async Task<WorkItem> LoadWorkItemAsync(Guid workItemId)
    {
        await using var context = CreateContext();
        return await context.WorkItems.SingleAsync(workItem => workItem.Id == workItemId);
    }

    private static WorkItem CreateEntity(Guid projectId, string title, WorkItemStatus status, int position)
    {
        var workItem = new WorkItem(projectId, title, position: position);
        workItem.ChangeStatus(status);
        return workItem;
    }

    // Create

    [Fact]
    public async Task CreateWorkItemAsync_WithValidInput_PersistsAndReturnsDto()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.CreateWorkItemAsync(
            owner.Id,
            Create(project.Id, "  Görev  ", "  Açıklama  ", WorkItemPriority.High, DueAtUtc));

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        var dto = result.Value!;
        Assert.NotEqual(Guid.Empty, dto.Id);
        Assert.Equal(project.Id, dto.ProjectId);
        Assert.Equal("Görev", dto.Title);
        Assert.Equal("Açıklama", dto.Description);
        Assert.Equal(WorkItemPriority.High, dto.Priority);
        Assert.Equal(DueAtUtc, dto.DueAtUtc);
        Assert.Null(dto.CompletedAtUtc);
        Assert.Equal(dto.CreatedAtUtc, dto.UpdatedAtUtc);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);

        var saved = await LoadWorkItemAsync(dto.Id);
        Assert.Equal("Görev", saved.Title);
        Assert.Equal(WorkItemPriority.High, saved.Priority);
        Assert.Equal(DueAtUtc, saved.DueAtUtc);
    }

    [Fact]
    public async Task CreateWorkItemAsync_NewWorkItem_HasTodoStatus()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.CreateWorkItemAsync(owner.Id, Create(project.Id));

        // Assert
        Assert.Equal(WorkItemStatus.Todo, result.Value!.Status);
        Assert.Equal(WorkItemStatus.Todo, (await LoadWorkItemAsync(result.Value.Id)).Status);
    }

    [Fact]
    public async Task CreateWorkItemAsync_WithoutPriority_UsesMedium()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.CreateWorkItemAsync(
            owner.Id,
            new CreateWorkItemRequest { ProjectId = project.Id, Title = "Görev" });

        // Assert
        Assert.Equal(WorkItemPriority.Medium, result.Value!.Priority);
        Assert.Null(result.Value.Description);
        Assert.Null(result.Value.DueAtUtc);
    }

    [Fact]
    public async Task CreateWorkItemAsync_WithLocalDueDate_StoresUtc()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var localDueAt = new DateTime(2027, 6, 1, 18, 0, 0, DateTimeKind.Local);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.CreateWorkItemAsync(owner.Id, Create(project.Id, dueAtUtc: localDueAt));

        // Assert
        Assert.Equal(localDueAt.ToUniversalTime(), result.Value!.DueAtUtc);
        Assert.Equal(DateTimeKind.Utc, result.Value.DueAtUtc!.Value.Kind);
        Assert.Equal(localDueAt.ToUniversalTime(), (await LoadWorkItemAsync(result.Value.Id)).DueAtUtc);
    }

    [Fact]
    public async Task CreateWorkItemAsync_InEmptyProject_StartsAtPositionZero()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();

        // Act
        var first = await CreateWorkItemAsync(owner.Id, project.Id, "Birinci");
        var second = await CreateWorkItemAsync(owner.Id, project.Id, "İkinci");
        var third = await CreateWorkItemAsync(owner.Id, project.Id, "Üçüncü");

        // Assert
        Assert.Equal([0, 1, 2], new[] { first.Position, second.Position, third.Position });
    }

    [Fact]
    public async Task CreateWorkItemAsync_AppendsAfterLastTodoItemOnly()
    {
        // Arrange: Todo sütununda 0 ve 5; diğer sütunlar ve diğer projeler hesaba katılmaz.
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var otherProject = new Project(owner.Id, "Diğer proje");
        await SeedAsync(
            otherProject,
            CreateEntity(project.Id, "todo-0", WorkItemStatus.Todo, 0),
            CreateEntity(project.Id, "todo-5", WorkItemStatus.Todo, 5),
            CreateEntity(project.Id, "progress-20", WorkItemStatus.InProgress, 20),
            CreateEntity(project.Id, "done-30", WorkItemStatus.Done, 30),
            CreateEntity(otherProject.Id, "other-todo-50", WorkItemStatus.Todo, 50));

        // Act
        var created = await CreateWorkItemAsync(owner.Id, project.Id, "Yeni");

        // Assert
        Assert.Equal(6, created.Position);
    }

    [Fact]
    public async Task CreateWorkItemAsync_WhenOnlyOtherColumnsHaveItems_StartsAtZero()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(
            CreateEntity(project.Id, "progress-3", WorkItemStatus.InProgress, 3),
            CreateEntity(project.Id, "done-7", WorkItemStatus.Done, 7));

        // Act
        var created = await CreateWorkItemAsync(owner.Id, project.Id, "Yeni");

        // Assert
        Assert.Equal(0, created.Position);
    }

    [Fact]
    public async Task CreateWorkItemAsync_InOtherUsersProject_ReturnsNotFoundAndSavesNothing()
    {
        // Arrange
        var (_, project) = await SeedOwnerWithProjectAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        await using var scope = CreateServiceScope();

        // Act
        var foreign = await scope.Service.CreateWorkItemAsync(stranger.Id, Create(project.Id));
        var unknown = await scope.Service.CreateWorkItemAsync(stranger.Id, Create(Guid.CreateVersion7()));

        // Assert
        Assert.Equal(ServiceResultStatus.NotFound, foreign.Status);
        Assert.Equal(unknown.Status, foreign.Status);
        Assert.Equal(unknown.ErrorMessage, foreign.ErrorMessage);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        await using var verifyContext = CreateContext();
        Assert.Equal(0, await verifyContext.WorkItems.CountAsync());
    }

    [Fact]
    public async Task CreateWorkItemAsync_WithEmptyIds_ReturnsInvalidInput()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var emptyOwner = await scope.Service.CreateWorkItemAsync(Guid.Empty, Create(project.Id));
        var emptyProject = await scope.Service.CreateWorkItemAsync(owner.Id, Create(Guid.Empty));

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyOwner.Status);
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyProject.Status);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
    }

    public static TheoryData<string, string?, int, DateTimeKind?> InvalidDetails => new()
    {
        { "", null, (int)WorkItemPriority.Medium, null },
        { "   ", null, (int)WorkItemPriority.Medium, null },
        { new string('a', WorkItem.MaxTitleLength + 1), null, (int)WorkItemPriority.Medium, null },
        { "Görev", new string('b', WorkItem.MaxDescriptionLength + 1), (int)WorkItemPriority.Medium, null },
        { "Görev", null, -1, null },
        { "Görev", null, 3, null },
        { "Görev", null, (int)WorkItemPriority.Medium, DateTimeKind.Unspecified }
    };

    private static DateTime? DueDateOfKind(DateTimeKind? kind) =>
        kind is null ? null : DateTime.SpecifyKind(new DateTime(2027, 1, 1, 12, 0, 0), kind.Value);

    [Theory]
    [MemberData(nameof(InvalidDetails))]
    public async Task CreateWorkItemAsync_WithInvalidDetails_ReturnsInvalidInputAndSavesNothing(
        string title,
        string? description,
        int priority,
        DateTimeKind? dueKind)
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.CreateWorkItemAsync(
            owner.Id,
            Create(project.Id, title, description, (WorkItemPriority)priority, DueDateOfKind(dueKind)));

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Null(result.Value);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        await using var verifyContext = CreateContext();
        Assert.Equal(0, await verifyContext.WorkItems.CountAsync());
    }

    [Fact]
    public async Task CreateWorkItemAsync_WithMaximumTextLengths_Succeeds()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.CreateWorkItemAsync(
            owner.Id,
            Create(project.Id, new string('a', WorkItem.MaxTitleLength), new string('b', WorkItem.MaxDescriptionLength)));

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
    }

    // Get

    [Fact]
    public async Task GetWorkItemAsync_OwnWorkItem_ReturnsDto()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetWorkItemAsync(owner.Id, created.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(created, result.Value);
    }

    [Fact]
    public async Task GetWorkItemAsync_OtherUsersAndUnknownWorkItem_ReturnIdenticalNotFound()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        await using var scope = CreateServiceScope();

        // Act
        var foreign = await scope.Service.GetWorkItemAsync(stranger.Id, created.Id);
        var unknown = await scope.Service.GetWorkItemAsync(stranger.Id, Guid.CreateVersion7());

        // Assert
        Assert.Equal(ServiceResultStatus.NotFound, foreign.Status);
        Assert.Equal(unknown.Status, foreign.Status);
        Assert.Equal(unknown.ErrorMessage, foreign.ErrorMessage);
        Assert.Null(foreign.Value);
    }

    [Fact]
    public async Task GetWorkItemAsync_WithEmptyIds_ReturnsInvalidInput()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        await using var scope = CreateServiceScope();

        // Act
        var emptyOwner = await scope.Service.GetWorkItemAsync(Guid.Empty, created.Id);
        var emptyItem = await scope.Service.GetWorkItemAsync(owner.Id, Guid.Empty);

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyOwner.Status);
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyItem.Status);
    }

    [Fact]
    public async Task GetProjectWorkItemsAsync_ReturnsKanbanOrder()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(
            CreateEntity(project.Id, "done-0", WorkItemStatus.Done, 0),
            CreateEntity(project.Id, "todo-1", WorkItemStatus.Todo, 1),
            CreateEntity(project.Id, "progress-0", WorkItemStatus.InProgress, 0),
            CreateEntity(project.Id, "todo-0", WorkItemStatus.Todo, 0));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetProjectWorkItemsAsync(owner.Id, project.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(["todo-0", "todo-1", "progress-0", "done-0"], result.Value!.Select(item => item.Title));
    }

    [Fact]
    public async Task GetProjectWorkItemsAsync_EmptyOwnProject_ReturnsEmptyList()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetProjectWorkItemsAsync(owner.Id, project.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Empty(result.Value!);
    }

    [Fact]
    public async Task GetProjectWorkItemsAsync_OtherUsersAndUnknownProject_ReturnIdenticalNotFound()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        await CreateWorkItemAsync(owner.Id, project.Id);
        await using var scope = CreateServiceScope();

        // Act
        var foreign = await scope.Service.GetProjectWorkItemsAsync(stranger.Id, project.Id);
        var unknown = await scope.Service.GetProjectWorkItemsAsync(stranger.Id, Guid.CreateVersion7());

        // Assert
        Assert.Equal(ServiceResultStatus.NotFound, foreign.Status);
        Assert.Equal(unknown.Status, foreign.Status);
        Assert.Equal(unknown.ErrorMessage, foreign.ErrorMessage);
        Assert.Null(foreign.Value);
    }

    [Fact]
    public async Task GetProjectWorkItemsAsync_WithEmptyIds_ReturnsInvalidInput()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var emptyOwner = await scope.Service.GetProjectWorkItemsAsync(Guid.Empty, project.Id);
        var emptyProject = await scope.Service.GetProjectWorkItemsAsync(owner.Id, Guid.Empty);

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyOwner.Status);
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyProject.Status);
    }

    [Fact]
    public async Task GetAllWorkItemsAsync_ReturnsOnlyOwnWorkItemsAcrossProjects()
    {
        // Arrange
        var (owner, firstProject) = await SeedOwnerWithProjectAsync("owner@example.com");
        var secondProject = new Project(owner.Id, "İkinci proje");
        await SeedAsync(secondProject);
        var (stranger, foreignProject) = await SeedOwnerWithProjectAsync("stranger@example.com");
        var own1 = await CreateWorkItemAsync(owner.Id, firstProject.Id, "Birinci");
        var own2 = await CreateWorkItemAsync(owner.Id, secondProject.Id, "İkinci");
        await CreateWorkItemAsync(stranger.Id, foreignProject.Id, "Yabancı");
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetAllWorkItemsAsync(owner.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(
            new[] { own1.Id, own2.Id }.Order(),
            result.Value!.Select(item => item.Id).Order());
    }

    [Fact]
    public async Task GetAllWorkItemsAsync_UserWithoutWorkItems_ReturnsEmptyList()
    {
        // Arrange
        var user = await SeedUserAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetAllWorkItemsAsync(user.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Empty(result.Value!);
    }

    [Fact]
    public async Task GetAllWorkItemsAsync_WithEmptyOwnerId_ReturnsInvalidInput()
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetAllWorkItemsAsync(Guid.Empty);

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, result.Status);
    }

    // Update

    [Fact]
    public async Task UpdateWorkItemAsync_WithValidInput_PersistsAllFields()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        var newDueAt = DueAtUtc.AddDays(7);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.UpdateWorkItemAsync(
            owner.Id,
            created.Id,
            Update("  Güncel görev ", " Güncel açıklama ", WorkItemPriority.Low, newDueAt));

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        var dto = result.Value!;
        Assert.Equal("Güncel görev", dto.Title);
        Assert.Equal("Güncel açıklama", dto.Description);
        Assert.Equal(WorkItemPriority.Low, dto.Priority);
        Assert.Equal(newDueAt, dto.DueAtUtc);
        Assert.Equal(created.Status, dto.Status);
        Assert.Equal(created.Position, dto.Position);
        Assert.Equal(created.CreatedAtUtc, dto.CreatedAtUtc);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);

        var saved = await LoadWorkItemAsync(created.Id);
        Assert.Equal("Güncel görev", saved.Title);
        Assert.Equal("Güncel açıklama", saved.Description);
        Assert.Equal(WorkItemPriority.Low, saved.Priority);
        Assert.Equal(newDueAt, saved.DueAtUtc);
    }

    [Fact]
    public async Task UpdateWorkItemAsync_WithNullValues_ClearsDescriptionAndDueDate()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.UpdateWorkItemAsync(
            owner.Id,
            created.Id,
            Update("Görev", "   ", WorkItemPriority.Medium, null));

        // Assert
        Assert.Null(result.Value!.Description);
        Assert.Null(result.Value.DueAtUtc);
        var saved = await LoadWorkItemAsync(created.Id);
        Assert.Null(saved.Description);
        Assert.Null(saved.DueAtUtc);
    }

    [Fact]
    public async Task UpdateWorkItemAsync_WithSameValues_KeepsUpdatedAtUtc()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.UpdateWorkItemAsync(
            owner.Id,
            created.Id,
            Update(created.Title, created.Description, created.Priority, created.DueAtUtc));

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(created.UpdatedAtUtc, result.Value!.UpdatedAtUtc);
        Assert.Equal(created.UpdatedAtUtc, (await LoadWorkItemAsync(created.Id)).UpdatedAtUtc);
    }

    [Theory]
    [MemberData(nameof(InvalidDetails))]
    public async Task UpdateWorkItemAsync_WithInvalidDetails_ReturnsInvalidInputAndKeepsAllData(
        string title,
        string? description,
        int priority,
        DateTimeKind? dueKind)
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.UpdateWorkItemAsync(
            owner.Id,
            created.Id,
            Update(title, description, (WorkItemPriority)priority, DueDateOfKind(dueKind)));

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, result.Status);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        var saved = await LoadWorkItemAsync(created.Id);
        Assert.Equal(created.Title, saved.Title);
        Assert.Equal(created.Description, saved.Description);
        Assert.Equal(created.Priority, saved.Priority);
        Assert.Equal(created.DueAtUtc, saved.DueAtUtc);
        Assert.Equal(created.UpdatedAtUtc, saved.UpdatedAtUtc);
    }

    [Fact]
    public async Task UpdateWorkItemAsync_WithValidTextButInvalidPriority_ChangesNothingInTrackedEntity()
    {
        // Arrange: geçerli başlık + geçersiz öncelik; başlık bile değişmemelidir.
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.UpdateWorkItemAsync(
            owner.Id,
            created.Id,
            Update("Yeni başlık", "Yeni açıklama", (WorkItemPriority)42, DueAtUtc.AddDays(1)));

        // Assert: aynı kapsamda bile kaydedilmeyi bekleyen değişiklik yoktur.
        Assert.Equal(ServiceResultStatus.InvalidInput, result.Status);
        Assert.False(scope.Context.ChangeTracker.HasChanges());
        Assert.Equal(created.Title, (await LoadWorkItemAsync(created.Id)).Title);
    }

    [Fact]
    public async Task UpdateWorkItemAsync_OtherUsersAndUnknownWorkItem_ReturnNotFoundAndKeepData()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        await using var scope = CreateServiceScope();

        // Act
        var foreign = await scope.Service.UpdateWorkItemAsync(stranger.Id, created.Id, Update("Ele geçirildi"));
        var unknown = await scope.Service.UpdateWorkItemAsync(stranger.Id, Guid.CreateVersion7(), Update("Ele geçirildi"));

        // Assert
        Assert.Equal(ServiceResultStatus.NotFound, foreign.Status);
        Assert.Equal(unknown.ErrorMessage, foreign.ErrorMessage);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        Assert.Equal(created.Title, (await LoadWorkItemAsync(created.Id)).Title);
    }

    [Fact]
    public async Task UpdateWorkItemAsync_WithEmptyIds_ReturnsInvalidInput()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        await using var scope = CreateServiceScope();

        // Act
        var emptyOwner = await scope.Service.UpdateWorkItemAsync(Guid.Empty, created.Id, Update());
        var emptyItem = await scope.Service.UpdateWorkItemAsync(owner.Id, Guid.Empty, Update());

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyOwner.Status);
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyItem.Status);
    }

    // Delete

    [Fact]
    public async Task DeleteWorkItemAsync_OwnWorkItem_DeletesAndNullsNotificationLink()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        await SeedAsync(new Notification(owner.Id, "Başlık", "Mesaj", NotificationType.DueSoon, created.Id));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.DeleteWorkItemAsync(owner.Id, created.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);
        await using var verifyContext = CreateContext();
        Assert.Equal(0, await verifyContext.WorkItems.CountAsync());
        Assert.Null((await verifyContext.Notifications.SingleAsync()).WorkItemId);
    }

    [Fact]
    public async Task DeleteWorkItemAsync_OtherUsersAndUnknownWorkItem_ReturnNotFoundAndKeepData()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        await using var scope = CreateServiceScope();

        // Act
        var foreign = await scope.Service.DeleteWorkItemAsync(stranger.Id, created.Id);
        var unknown = await scope.Service.DeleteWorkItemAsync(owner.Id, Guid.CreateVersion7());

        // Assert
        Assert.Equal(ServiceResultStatus.NotFound, foreign.Status);
        Assert.Equal(ServiceResultStatus.NotFound, unknown.Status);
        Assert.Equal(unknown.ErrorMessage, foreign.ErrorMessage);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        await using var verifyContext = CreateContext();
        Assert.Equal(1, await verifyContext.WorkItems.CountAsync());
    }

    [Fact]
    public async Task DeleteWorkItemAsync_WithEmptyIds_ReturnsInvalidInput()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        await using var scope = CreateServiceScope();

        // Act
        var emptyOwner = await scope.Service.DeleteWorkItemAsync(Guid.Empty, created.Id);
        var emptyItem = await scope.Service.DeleteWorkItemAsync(owner.Id, Guid.Empty);

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyOwner.Status);
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyItem.Status);
        await using var verifyContext = CreateContext();
        Assert.Equal(1, await verifyContext.WorkItems.CountAsync());
    }

    // Errors and cancellation

    [Fact]
    public async Task CreateWorkItemAsync_WhenSaveFails_PropagatesException()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var failure = new DbUpdateException("Beklenmeyen veritabanı hatası");
        await using var scope = CreateServiceScope(saveFailure: failure);

        // Act
        var exception = await Assert.ThrowsAsync<DbUpdateException>(
            () => scope.Service.CreateWorkItemAsync(owner.Id, Create(project.Id)));

        // Assert
        Assert.Same(failure, exception);
    }

    [Fact]
    public async Task UpdateWorkItemAsync_WhenSaveFails_PropagatesExceptionAndKeepsData()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        await using var scope = CreateServiceScope(saveFailure: new DbUpdateException("Beklenmeyen veritabanı hatası"));

        // Act
        await Assert.ThrowsAsync<DbUpdateException>(
            () => scope.Service.UpdateWorkItemAsync(owner.Id, created.Id, Update()));

        // Assert
        Assert.Equal(created.Title, (await LoadWorkItemAsync(created.Id)).Title);
    }

    [Fact]
    public async Task Operations_WithCanceledToken_ThrowOperationCanceled()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var created = await CreateWorkItemAsync(owner.Id, project.Id);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var token = cancellation.Token;
        await using var scope = CreateServiceScope();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.CreateWorkItemAsync(owner.Id, Create(project.Id, "Yeni"), token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.GetWorkItemAsync(owner.Id, created.Id, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.GetProjectWorkItemsAsync(owner.Id, project.Id, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.GetAllWorkItemsAsync(owner.Id, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.UpdateWorkItemAsync(owner.Id, created.Id, Update(), token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.DeleteWorkItemAsync(owner.Id, created.Id, token));

        await using var verifyContext = CreateContext();
        Assert.Equal(created.Title, (await verifyContext.WorkItems.SingleAsync()).Title);
    }
}
