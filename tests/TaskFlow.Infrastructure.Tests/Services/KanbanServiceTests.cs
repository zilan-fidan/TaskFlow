using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Kanban;
using TaskFlow.Application.Services;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Persistence.Repositories;
using TaskFlow.Infrastructure.Tests.TestDoubles;

namespace TaskFlow.Infrastructure.Tests.Services;

public class KanbanServiceTests : SqliteDatabaseTestBase
{
    private sealed class ServiceScope : IAsyncDisposable
    {
        public required TaskFlowDbContext Context { get; init; }
        public required TrackingUnitOfWork UnitOfWork { get; init; }
        public required KanbanService Service { get; init; }

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private ServiceScope CreateServiceScope(Exception? saveFailure = null)
    {
        var context = CreateContext();
        var unitOfWork = new TrackingUnitOfWork(new EfUnitOfWork(context)) { FailWith = saveFailure };
        var service = new KanbanService(
            new ProjectRepository(context),
            new WorkItemRepository(context),
            new NotificationRepository(context),
            unitOfWork);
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

    private static WorkItem Item(Guid projectId, string title, WorkItemStatus status, int position)
    {
        var item = new WorkItem(projectId, title, position: position);
        item.ChangeStatus(status);
        return item;
    }

    /// <summary>Veritabanından yeni bir context ile sütunu (başlık, konum) olarak okur.</summary>
    private async Task<List<(string Title, int Position)>> ReadColumnAsync(Guid projectId, WorkItemStatus status)
    {
        await using var context = CreateContext();
        var items = await context.WorkItems
            .Where(item => item.ProjectId == projectId && item.Status == status)
            .ToListAsync();
        return items
            .OrderBy(item => item.Position)
            .ThenBy(item => item.Id)
            .Select(item => (item.Title, item.Position))
            .ToList();
    }

    private async Task<WorkItem> LoadAsync(Guid workItemId)
    {
        await using var context = CreateContext();
        return await context.WorkItems.SingleAsync(item => item.Id == workItemId);
    }

    private static MoveWorkItemRequest Move(WorkItemStatus status, int position) =>
        new() { TargetStatus = status, TargetPosition = position };

    private static void AssertContiguous(IEnumerable<(string Title, int Position)> column) =>
        Assert.Equal(Enumerable.Range(0, column.Count()), column.Select(entry => entry.Position));

    // Board

    [Fact]
    public async Task GetBoardAsync_ReturnsAllColumnsInEnumOrderWithOrderedItems()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(
            Item(project.Id, "done-0", WorkItemStatus.Done, 0),
            Item(project.Id, "todo-1", WorkItemStatus.Todo, 1),
            Item(project.Id, "progress-0", WorkItemStatus.InProgress, 0),
            Item(project.Id, "todo-0", WorkItemStatus.Todo, 0));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetBoardAsync(owner.Id, project.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        var board = result.Value!;
        Assert.Equal(project.Id, board.ProjectId);
        Assert.Equal("Proje", board.ProjectName);
        Assert.Equal(
            [WorkItemStatus.Todo, WorkItemStatus.InProgress, WorkItemStatus.Done],
            board.Columns.Select(column => column.Status));
        Assert.Equal(["todo-0", "todo-1"], board.Columns[0].WorkItems.Select(item => item.Title));
        Assert.Equal(["progress-0"], board.Columns[1].WorkItems.Select(item => item.Title));
        Assert.Equal(["done-0"], board.Columns[2].WorkItems.Select(item => item.Title));
        Assert.All(board.Columns, column =>
            Assert.All(column.WorkItems, item => Assert.Equal(column.Status, item.Status)));
    }

    [Fact]
    public async Task GetBoardAsync_ProjectWithoutItems_ReturnsThreeEmptyColumns()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetBoardAsync(owner.Id, project.Id);

        // Assert
        Assert.Equal(Enum.GetValues<WorkItemStatus>().Length, result.Value!.Columns.Count);
        Assert.All(result.Value.Columns, column => Assert.Empty(column.WorkItems));
    }

    [Fact]
    public async Task GetBoardAsync_ReturnsEmptyColumnsBesideFilledOnes()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await SeedAsync(Item(project.Id, "progress-0", WorkItemStatus.InProgress, 0));
        await using var scope = CreateServiceScope();

        // Act
        var board = (await scope.Service.GetBoardAsync(owner.Id, project.Id)).Value!;

        // Assert
        Assert.Empty(board.Columns.Single(column => column.Status == WorkItemStatus.Todo).WorkItems);
        Assert.Single(board.Columns.Single(column => column.Status == WorkItemStatus.InProgress).WorkItems);
        Assert.Empty(board.Columns.Single(column => column.Status == WorkItemStatus.Done).WorkItems);
    }

    [Fact]
    public async Task GetBoardAsync_WithEqualPositions_OrdersById()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var items = Enumerable.Range(0, 4).Select(i => Item(project.Id, $"görev-{i}", WorkItemStatus.Todo, 0)).ToList();
        await SeedAsync([.. Enumerable.Reverse(items)]);
        await using var scope = CreateServiceScope();

        // Act
        var board = (await scope.Service.GetBoardAsync(owner.Id, project.Id)).Value!;

        // Assert
        Assert.Equal(items.Select(item => item.Id).Order(), board.Columns[0].WorkItems.Select(item => item.Id));
    }

    [Fact]
    public async Task GetBoardAsync_ExcludesOtherProjectsItems()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var otherProject = new Project(owner.Id, "Diğer");
        await SeedAsync(otherProject, Item(project.Id, "bu", WorkItemStatus.Todo, 0), Item(otherProject.Id, "diğer", WorkItemStatus.Todo, 0));
        await using var scope = CreateServiceScope();

        // Act
        var board = (await scope.Service.GetBoardAsync(owner.Id, project.Id)).Value!;

        // Assert
        Assert.Equal(["bu"], board.Columns.SelectMany(column => column.WorkItems).Select(item => item.Title));
    }

    [Fact]
    public async Task GetBoardAsync_OtherUsersAndUnknownProject_ReturnIdenticalNotFound()
    {
        // Arrange
        var (_, project) = await SeedOwnerWithProjectAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        await using var scope = CreateServiceScope();

        // Act
        var foreign = await scope.Service.GetBoardAsync(stranger.Id, project.Id);
        var unknown = await scope.Service.GetBoardAsync(stranger.Id, Guid.CreateVersion7());

        // Assert
        Assert.Equal(ServiceResultStatus.NotFound, foreign.Status);
        Assert.Equal(unknown.Status, foreign.Status);
        Assert.Equal(unknown.ErrorMessage, foreign.ErrorMessage);
        Assert.Null(foreign.Value);
    }

    [Fact]
    public async Task GetBoardAsync_WithEmptyIds_ReturnsInvalidInput()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var emptyOwner = await scope.Service.GetBoardAsync(Guid.Empty, project.Id);
        var emptyProject = await scope.Service.GetBoardAsync(owner.Id, Guid.Empty);

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyOwner.Status);
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyProject.Status);
    }

    // Move within the same column

    private async Task<(UserAccount Owner, Project Project, WorkItem A, WorkItem B, WorkItem C, WorkItem D)> SeedTodoColumnAsync()
    {
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var a = Item(project.Id, "A", WorkItemStatus.Todo, 0);
        var b = Item(project.Id, "B", WorkItemStatus.Todo, 1);
        var c = Item(project.Id, "C", WorkItemStatus.Todo, 2);
        var d = Item(project.Id, "D", WorkItemStatus.Todo, 3);
        await SeedAsync(a, b, c, d);
        return (owner, project, a, b, c, d);
    }

    [Fact]
    public async Task MoveWorkItemAsync_WithinColumnDown_ReordersAndSavesOnce()
    {
        // Arrange
        var (owner, project, a, _, _, _) = await SeedTodoColumnAsync();
        await using var scope = CreateServiceScope();

        // Act: A çıkarılınca [B, C, D]; indeks 2'ye ekleme → [B, C, A, D].
        var result = await scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(WorkItemStatus.Todo, 2));

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);
        var column = await ReadColumnAsync(project.Id, WorkItemStatus.Todo);
        Assert.Equal([("B", 0), ("C", 1), ("A", 2), ("D", 3)], column);
        Assert.Equal(["B", "C", "A", "D"], result.Value!.Columns[0].WorkItems.Select(item => item.Title));
    }

    [Fact]
    public async Task MoveWorkItemAsync_WithinColumnUp_Reorders()
    {
        // Arrange
        var (owner, project, _, _, c, _) = await SeedTodoColumnAsync();
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.MoveWorkItemAsync(owner.Id, c.Id, Move(WorkItemStatus.Todo, 1));

        // Assert
        Assert.Equal([("A", 0), ("C", 1), ("B", 2), ("D", 3)], await ReadColumnAsync(project.Id, WorkItemStatus.Todo));
    }

    [Fact]
    public async Task MoveWorkItemAsync_WithinColumnToFirstPosition_Reorders()
    {
        // Arrange
        var (owner, project, _, _, _, d) = await SeedTodoColumnAsync();
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.MoveWorkItemAsync(owner.Id, d.Id, Move(WorkItemStatus.Todo, 0));

        // Assert
        Assert.Equal([("D", 0), ("A", 1), ("B", 2), ("C", 3)], await ReadColumnAsync(project.Id, WorkItemStatus.Todo));
    }

    [Fact]
    public async Task MoveWorkItemAsync_WithinColumnToLastPosition_Reorders()
    {
        // Arrange
        var (owner, project, a, _, _, _) = await SeedTodoColumnAsync();
        await using var scope = CreateServiceScope();

        // Act: taşınan görev hariç 3 görev var; son ekleme indeksi 3.
        await scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(WorkItemStatus.Todo, 3));

        // Assert
        Assert.Equal([("B", 0), ("C", 1), ("D", 2), ("A", 3)], await ReadColumnAsync(project.Id, WorkItemStatus.Todo));
    }

    [Fact]
    public async Task MoveWorkItemAsync_ToCurrentPosition_DoesNotSaveOrTouchTimestamps()
    {
        // Arrange
        var (owner, project, _, b, _, _) = await SeedTodoColumnAsync();
        var before = await LoadAsync(b.Id);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.MoveWorkItemAsync(owner.Id, b.Id, Move(WorkItemStatus.Todo, 1));

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        Assert.False(scope.Context.ChangeTracker.HasChanges());
        Assert.Equal(before.UpdatedAtUtc, (await LoadAsync(b.Id)).UpdatedAtUtc);
        Assert.Equal([("A", 0), ("B", 1), ("C", 2), ("D", 3)], await ReadColumnAsync(project.Id, WorkItemStatus.Todo));
    }

    [Fact]
    public async Task MoveWorkItemAsync_OnlyChangesItemsWhosePositionChanged()
    {
        // Arrange
        var (owner, _, a, b, c, d) = await SeedTodoColumnAsync();
        var dBefore = await LoadAsync(d.Id);
        await using var scope = CreateServiceScope();

        // Act: A ile B yer değiştirir; C ve D'nin konumu aynı kalır.
        await scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(WorkItemStatus.Todo, 1));

        // Assert
        Assert.Equal(1, (await LoadAsync(a.Id)).Position);
        Assert.Equal(0, (await LoadAsync(b.Id)).Position);
        Assert.Equal(2, (await LoadAsync(c.Id)).Position);
        Assert.Equal(dBefore.UpdatedAtUtc, (await LoadAsync(d.Id)).UpdatedAtUtc);
    }

    // Move across columns

    [Fact]
    public async Task MoveWorkItemAsync_ToOtherColumn_ChangesStatusAndRenumbersBothColumns()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var a = Item(project.Id, "A", WorkItemStatus.Todo, 0);
        var b = Item(project.Id, "B", WorkItemStatus.Todo, 1);
        var c = Item(project.Id, "C", WorkItemStatus.Todo, 2);
        var x = Item(project.Id, "X", WorkItemStatus.InProgress, 0);
        var y = Item(project.Id, "Y", WorkItemStatus.InProgress, 1);
        await SeedAsync(a, b, c, x, y);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.MoveWorkItemAsync(owner.Id, b.Id, Move(WorkItemStatus.InProgress, 1));

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);
        Assert.Equal(WorkItemStatus.InProgress, (await LoadAsync(b.Id)).Status);
        Assert.Equal([("A", 0), ("C", 1)], await ReadColumnAsync(project.Id, WorkItemStatus.Todo));
        Assert.Equal([("X", 0), ("B", 1), ("Y", 2)], await ReadColumnAsync(project.Id, WorkItemStatus.InProgress));
    }

    [Fact]
    public async Task MoveWorkItemAsync_ToOtherColumnFirstAndLastPosition_Works()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var a = Item(project.Id, "A", WorkItemStatus.Todo, 0);
        var b = Item(project.Id, "B", WorkItemStatus.Todo, 1);
        var x = Item(project.Id, "X", WorkItemStatus.InProgress, 0);
        var y = Item(project.Id, "Y", WorkItemStatus.InProgress, 1);
        await SeedAsync(a, b, x, y);

        // Act: A en başa, ardından B en sona (hedefte 3 görev varken indeks 3).
        await using (var scope = CreateServiceScope())
        {
            await scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(WorkItemStatus.InProgress, 0));
        }
        await using (var scope = CreateServiceScope())
        {
            await scope.Service.MoveWorkItemAsync(owner.Id, b.Id, Move(WorkItemStatus.InProgress, 3));
        }

        // Assert
        Assert.Empty(await ReadColumnAsync(project.Id, WorkItemStatus.Todo));
        Assert.Equal([("A", 0), ("X", 1), ("Y", 2), ("B", 3)], await ReadColumnAsync(project.Id, WorkItemStatus.InProgress));
    }

    [Fact]
    public async Task MoveWorkItemAsync_IntoEmptyColumn_PlacesAtZero()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var a = Item(project.Id, "A", WorkItemStatus.Todo, 0);
        var b = Item(project.Id, "B", WorkItemStatus.Todo, 1);
        await SeedAsync(a, b);
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(WorkItemStatus.InProgress, 0));

        // Assert
        Assert.Equal([("B", 0)], await ReadColumnAsync(project.Id, WorkItemStatus.Todo));
        Assert.Equal([("A", 0)], await ReadColumnAsync(project.Id, WorkItemStatus.InProgress));
    }

    [Fact]
    public async Task MoveWorkItemAsync_DoesNotTouchUnaffectedColumnOrOtherProjects()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var otherProject = new Project(owner.Id, "Diğer");
        var a = Item(project.Id, "A", WorkItemStatus.Todo, 0);
        var done = Item(project.Id, "Done-5", WorkItemStatus.Done, 5);
        var other = Item(otherProject.Id, "Other-7", WorkItemStatus.InProgress, 7);
        await SeedAsync(otherProject, a, done, other);
        var doneBefore = await LoadAsync(done.Id);
        var otherBefore = await LoadAsync(other.Id);
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(WorkItemStatus.InProgress, 0));

        // Assert: Done sütunundaki boşluklu konum (5) ve diğer proje olduğu gibi kalır.
        var doneAfter = await LoadAsync(done.Id);
        var otherAfter = await LoadAsync(other.Id);
        Assert.Equal(5, doneAfter.Position);
        Assert.Equal(doneBefore.UpdatedAtUtc, doneAfter.UpdatedAtUtc);
        Assert.Equal(7, otherAfter.Position);
        Assert.Equal(WorkItemStatus.InProgress, otherAfter.Status);
        Assert.Equal(otherBefore.UpdatedAtUtc, otherAfter.UpdatedAtUtc);
    }

    [Fact]
    public async Task MoveWorkItemAsync_NormalizesGapsAndDuplicatesInAffectedColumns()
    {
        // Arrange: Todo'da boşluklu (0, 5, 9) ve InProgress'te tekrarlı (2, 2) konumlar.
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var a = Item(project.Id, "A", WorkItemStatus.Todo, 0);
        var b = Item(project.Id, "B", WorkItemStatus.Todo, 5);
        var c = Item(project.Id, "C", WorkItemStatus.Todo, 9);
        var x = Item(project.Id, "X", WorkItemStatus.InProgress, 2);
        var y = Item(project.Id, "Y", WorkItemStatus.InProgress, 2);
        await SeedAsync(a, b, c, x, y);
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.MoveWorkItemAsync(owner.Id, b.Id, Move(WorkItemStatus.InProgress, 2));

        // Assert
        var todo = await ReadColumnAsync(project.Id, WorkItemStatus.Todo);
        var inProgress = await ReadColumnAsync(project.Id, WorkItemStatus.InProgress);
        Assert.Equal(["A", "C"], todo.Select(entry => entry.Title));
        AssertContiguous(todo);
        Assert.Equal("B", inProgress[^1].Title);
        Assert.Equal(3, inProgress.Count);
        AssertContiguous(inProgress);
    }

    [Fact]
    public async Task MoveWorkItemAsync_SequenceOfMoves_KeepsEveryColumnContiguous()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var items = Enumerable.Range(0, 6).Select(i => Item(project.Id, $"T{i}", WorkItemStatus.Todo, i)).ToList();
        await SeedAsync([.. items]);
        (int Item, WorkItemStatus Status, int Position)[] moves =
        [
            (0, WorkItemStatus.InProgress, 0),
            (3, WorkItemStatus.Done, 0),
            (5, WorkItemStatus.InProgress, 0),
            (0, WorkItemStatus.InProgress, 1),
            (1, WorkItemStatus.Done, 1),
            (3, WorkItemStatus.Todo, 0),
            (2, WorkItemStatus.Todo, 2)
        ];

        // Act
        foreach (var (index, status, position) in moves)
        {
            await using var scope = CreateServiceScope();
            var result = await scope.Service.MoveWorkItemAsync(owner.Id, items[index].Id, Move(status, position));
            Assert.Equal(ServiceResultStatus.Success, result.Status);
        }

        // Assert
        var columns = new List<List<(string Title, int Position)>>();
        foreach (var status in Enum.GetValues<WorkItemStatus>())
        {
            var column = await ReadColumnAsync(project.Id, status);
            AssertContiguous(column);
            columns.Add(column);
        }
        Assert.Equal(6, columns.Sum(column => column.Count));
        Assert.Equal(["T3", "T4", "T2"], columns[0].Select(entry => entry.Title));
        Assert.Equal(["T5", "T0"], columns[1].Select(entry => entry.Title));
        Assert.Equal(["T1"], columns[2].Select(entry => entry.Title));
    }

    // Completion date

    [Fact]
    public async Task MoveWorkItemAsync_IntoDone_SetsCompletedAtUtc()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var a = Item(project.Id, "A", WorkItemStatus.InProgress, 0);
        await SeedAsync(a);
        await using var scope = CreateServiceScope();
        var before = DateTime.UtcNow;

        // Act
        var result = await scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(WorkItemStatus.Done, 0));
        var after = DateTime.UtcNow;

        // Assert
        var saved = await LoadAsync(a.Id);
        Assert.Equal(WorkItemStatus.Done, saved.Status);
        Assert.NotNull(saved.CompletedAtUtc);
        Assert.InRange(saved.CompletedAtUtc.Value, before, after);
        Assert.Equal(saved.CompletedAtUtc, result.Value!.Columns[2].WorkItems.Single().CompletedAtUtc);
    }

    [Fact]
    public async Task MoveWorkItemAsync_OutOfDone_ClearsCompletedAtUtc()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var a = Item(project.Id, "A", WorkItemStatus.Done, 0);
        await SeedAsync(a);
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(WorkItemStatus.Todo, 0));

        // Assert
        var saved = await LoadAsync(a.Id);
        Assert.Equal(WorkItemStatus.Todo, saved.Status);
        Assert.Null(saved.CompletedAtUtc);
    }

    [Fact]
    public async Task MoveWorkItemAsync_WithinDone_KeepsCompletedAtUtc()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var a = Item(project.Id, "A", WorkItemStatus.Done, 0);
        var b = Item(project.Id, "B", WorkItemStatus.Done, 1);
        await SeedAsync(a, b);
        var completedAt = (await LoadAsync(a.Id)).CompletedAtUtc;
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(WorkItemStatus.Done, 1));

        // Assert
        var saved = await LoadAsync(a.Id);
        Assert.Equal(1, saved.Position);
        Assert.Equal(completedAt, saved.CompletedAtUtc);
    }

    // Validation and ownership

    [Theory]
    [InlineData(WorkItemStatus.Todo, -1)]
    [InlineData(WorkItemStatus.Todo, 4)]
    [InlineData(WorkItemStatus.InProgress, -1)]
    [InlineData(WorkItemStatus.InProgress, 1)]
    public async Task MoveWorkItemAsync_WithOutOfRangePosition_ReturnsInvalidInputAndChangesNothing(
        WorkItemStatus targetStatus,
        int targetPosition)
    {
        // Arrange: Todo'da 4 görev (taşınan hariç 3 → geçerli 0..3), InProgress boş (geçerli 0).
        var (owner, project, a, _, _, _) = await SeedTodoColumnAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(targetStatus, targetPosition));

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, result.Status);
        Assert.Null(result.Value);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        Assert.False(scope.Context.ChangeTracker.HasChanges());
        Assert.Equal([("A", 0), ("B", 1), ("C", 2), ("D", 3)], await ReadColumnAsync(project.Id, WorkItemStatus.Todo));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    [InlineData(99)]
    public async Task MoveWorkItemAsync_WithUndefinedStatus_ReturnsInvalidInput(int status)
    {
        // Arrange
        var (owner, _, a, _, _, _) = await SeedTodoColumnAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move((WorkItemStatus)status, 0));

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, result.Status);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        Assert.Equal(WorkItemStatus.Todo, (await LoadAsync(a.Id)).Status);
    }

    [Fact]
    public async Task MoveWorkItemAsync_WithEmptyIds_ReturnsInvalidInput()
    {
        // Arrange
        var (owner, _, a, _, _, _) = await SeedTodoColumnAsync();
        await using var scope = CreateServiceScope();

        // Act
        var emptyOwner = await scope.Service.MoveWorkItemAsync(Guid.Empty, a.Id, Move(WorkItemStatus.Done, 0));
        var emptyItem = await scope.Service.MoveWorkItemAsync(owner.Id, Guid.Empty, Move(WorkItemStatus.Done, 0));

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyOwner.Status);
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyItem.Status);
        Assert.Equal(WorkItemStatus.Todo, (await LoadAsync(a.Id)).Status);
    }

    [Fact]
    public async Task MoveWorkItemAsync_OtherUsersAndUnknownWorkItem_ReturnIdenticalNotFoundAndChangeNothing()
    {
        // Arrange
        var (_, project, a, _, _, _) = await SeedTodoColumnAsync();
        var stranger = await SeedUserAsync("stranger@example.com");
        await using var scope = CreateServiceScope();

        // Act
        var foreign = await scope.Service.MoveWorkItemAsync(stranger.Id, a.Id, Move(WorkItemStatus.Done, 0));
        var unknown = await scope.Service.MoveWorkItemAsync(stranger.Id, Guid.CreateVersion7(), Move(WorkItemStatus.Done, 0));

        // Assert
        Assert.Equal(ServiceResultStatus.NotFound, foreign.Status);
        Assert.Equal(unknown.Status, foreign.Status);
        Assert.Equal(unknown.ErrorMessage, foreign.ErrorMessage);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        Assert.Equal([("A", 0), ("B", 1), ("C", 2), ("D", 3)], await ReadColumnAsync(project.Id, WorkItemStatus.Todo));
    }

    // Errors and cancellation

    [Fact]
    public async Task MoveWorkItemAsync_WhenSaveFails_PropagatesExceptionAndKeepsData()
    {
        // Arrange
        var (owner, project, a, _, _, _) = await SeedTodoColumnAsync();
        var failure = new DbUpdateException("Beklenmeyen veritabanı hatası");
        await using var scope = CreateServiceScope(saveFailure: failure);

        // Act
        var exception = await Assert.ThrowsAsync<DbUpdateException>(
            () => scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(WorkItemStatus.Done, 0)));

        // Assert
        Assert.Same(failure, exception);
        Assert.Equal([("A", 0), ("B", 1), ("C", 2), ("D", 3)], await ReadColumnAsync(project.Id, WorkItemStatus.Todo));
    }

    [Fact]
    public async Task Operations_WithCanceledToken_ThrowOperationCanceled()
    {
        // Arrange
        var (owner, project, a, _, _, _) = await SeedTodoColumnAsync();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await using var scope = CreateServiceScope();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.GetBoardAsync(owner.Id, project.Id, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(WorkItemStatus.Done, 0), cancellation.Token));

        Assert.Equal(WorkItemStatus.Todo, (await LoadAsync(a.Id)).Status);
    }

    // StatusChanged notifications

    private async Task<List<Notification>> ReadNotificationsAsync()
    {
        await using var context = CreateContext();
        return await context.Notifications.ToListAsync();
    }

    [Fact]
    public async Task MoveWorkItemAsync_ToOtherColumn_CreatesStatusChangedNotificationInSameSave()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var item = Item(project.Id, "Arayüz tasarımı", WorkItemStatus.Todo, 0);
        await SeedAsync(item);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.MoveWorkItemAsync(owner.Id, item.Id, Move(WorkItemStatus.InProgress, 0));

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);
        Assert.Equal(WorkItemStatus.InProgress, (await LoadAsync(item.Id)).Status);

        var notification = Assert.Single(await ReadNotificationsAsync());
        Assert.Equal(NotificationType.StatusChanged, notification.Type);
        Assert.Equal(owner.Id, notification.UserId);
        Assert.Equal(item.Id, notification.WorkItemId);
        Assert.Null(notification.ReminderDueAtUtc);
        Assert.False(notification.IsRead);
        Assert.Equal("Görev durumu değişti", notification.Title);
        Assert.Equal(
            "\"Arayüz tasarımı\" görevi Yapılacak durumundan Devam Ediyor durumuna taşındı.",
            notification.Message);
    }

    [Theory]
    [InlineData(WorkItemStatus.Todo, WorkItemStatus.InProgress, "Yapılacak", "Devam Ediyor")]
    [InlineData(WorkItemStatus.Todo, WorkItemStatus.Done, "Yapılacak", "Tamamlandı")]
    [InlineData(WorkItemStatus.InProgress, WorkItemStatus.Todo, "Devam Ediyor", "Yapılacak")]
    [InlineData(WorkItemStatus.InProgress, WorkItemStatus.Done, "Devam Ediyor", "Tamamlandı")]
    [InlineData(WorkItemStatus.Done, WorkItemStatus.Todo, "Tamamlandı", "Yapılacak")]
    [InlineData(WorkItemStatus.Done, WorkItemStatus.InProgress, "Tamamlandı", "Devam Ediyor")]
    public async Task MoveWorkItemAsync_StatusChange_UsesTurkishStatusNames(
        WorkItemStatus from,
        WorkItemStatus to,
        string fromName,
        string toName)
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var item = Item(project.Id, "Rapor", from, 0);
        await SeedAsync(item);
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.MoveWorkItemAsync(owner.Id, item.Id, Move(to, 0));

        // Assert
        var notification = Assert.Single(await ReadNotificationsAsync());
        Assert.Equal($"\"Rapor\" görevi {fromName} durumundan {toName} durumuna taşındı.", notification.Message);
    }

    [Fact]
    public async Task MoveWorkItemAsync_IntoDone_SavesCompletionAndNotificationTogether()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var item = Item(project.Id, "Görev", WorkItemStatus.InProgress, 0);
        await SeedAsync(item);
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.MoveWorkItemAsync(owner.Id, item.Id, Move(WorkItemStatus.Done, 0));

        // Assert
        Assert.Equal(1, scope.UnitOfWork.SaveCount);
        Assert.NotNull((await LoadAsync(item.Id)).CompletedAtUtc);
        Assert.Single(await ReadNotificationsAsync());
    }

    [Fact]
    public async Task MoveWorkItemAsync_WithinSameColumn_DoesNotCreateNotification()
    {
        // Arrange
        var (owner, project, a, _, _, _) = await SeedTodoColumnAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(WorkItemStatus.Todo, 3));

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);
        Assert.Equal([("B", 0), ("C", 1), ("D", 2), ("A", 3)], await ReadColumnAsync(project.Id, WorkItemStatus.Todo));
        Assert.Empty(await ReadNotificationsAsync());
    }

    [Fact]
    public async Task MoveWorkItemAsync_ToCurrentPosition_DoesNotCreateNotification()
    {
        // Arrange
        var (owner, _, _, b, _, _) = await SeedTodoColumnAsync();
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.MoveWorkItemAsync(owner.Id, b.Id, Move(WorkItemStatus.Todo, 1));

        // Assert
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        Assert.Empty(await ReadNotificationsAsync());
    }

    [Fact]
    public async Task MoveWorkItemAsync_RepeatedStatusChanges_CreateOneNotificationEach()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var item = Item(project.Id, "Görev", WorkItemStatus.Todo, 0);
        await SeedAsync(item);

        // Act: Todo → InProgress → Todo → InProgress (StatusChanged unique indeksle kısıtlanmaz).
        foreach (var status in new[] { WorkItemStatus.InProgress, WorkItemStatus.Todo, WorkItemStatus.InProgress })
        {
            await using var scope = CreateServiceScope();
            await scope.Service.MoveWorkItemAsync(owner.Id, item.Id, Move(status, 0));
        }

        // Assert
        var notifications = await ReadNotificationsAsync();
        Assert.Equal(3, notifications.Count);
        Assert.All(notifications, n =>
        {
            Assert.Equal(NotificationType.StatusChanged, n.Type);
            Assert.Equal(item.Id, n.WorkItemId);
        });
    }

    [Theory]
    [InlineData(WorkItemStatus.InProgress, -1)]
    [InlineData(WorkItemStatus.InProgress, 1)]
    [InlineData((WorkItemStatus)99, 0)]
    public async Task MoveWorkItemAsync_InvalidMove_DoesNotCreateNotification(WorkItemStatus status, int position)
    {
        // Arrange
        var (owner, _, a, _, _, _) = await SeedTodoColumnAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(status, position));

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, result.Status);
        Assert.False(scope.Context.ChangeTracker.HasChanges());
        Assert.Empty(await ReadNotificationsAsync());
    }

    [Fact]
    public async Task MoveWorkItemAsync_OtherUsersWorkItem_DoesNotCreateNotification()
    {
        // Arrange
        var (_, _, a, _, _, _) = await SeedTodoColumnAsync();
        var stranger = await SeedUserAsync("stranger@example.com");
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.MoveWorkItemAsync(stranger.Id, a.Id, Move(WorkItemStatus.Done, 0));

        // Assert
        Assert.Equal(ServiceResultStatus.NotFound, result.Status);
        Assert.Empty(await ReadNotificationsAsync());
    }

    [Fact]
    public async Task MoveWorkItemAsync_WhenSaveFails_PersistsNeitherMoveNorNotification()
    {
        // Arrange
        var (owner, project, a, _, _, _) = await SeedTodoColumnAsync();
        await using var scope = CreateServiceScope(saveFailure: new DbUpdateException("Beklenmeyen veritabanı hatası"));

        // Act
        await Assert.ThrowsAsync<DbUpdateException>(
            () => scope.Service.MoveWorkItemAsync(owner.Id, a.Id, Move(WorkItemStatus.InProgress, 0)));

        // Assert
        Assert.Empty(await ReadNotificationsAsync());
        Assert.Equal(WorkItemStatus.Todo, (await LoadAsync(a.Id)).Status);
        Assert.Empty(await ReadColumnAsync(project.Id, WorkItemStatus.InProgress));
    }

    [Fact]
    public async Task MoveWorkItemAsync_WhenDatabaseRejectsNotificationInsert_RollsBackMoveToo()
    {
        // Arrange: test veritabanında bildirim eklemeyi reddeden bir trigger; görev güncellemeleri
        // ile bildirim aynı işlemde olduğundan hiçbiri kalıcı olmamalıdır.
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var item = Item(project.Id, "Görev", WorkItemStatus.Todo, 0);
        var other = Item(project.Id, "Diğer", WorkItemStatus.Todo, 1);
        await SeedAsync(item, other);
        await using (var command = Connection.CreateCommand())
        {
            command.CommandText = """
                CREATE TRIGGER reject_notifications BEFORE INSERT ON Notifications
                BEGIN SELECT RAISE(ABORT, 'bildirim reddedildi'); END;
                """;
            await command.ExecuteNonQueryAsync();
        }

        await using var scope = CreateServiceScope();

        // Act
        await Assert.ThrowsAsync<DbUpdateException>(
            () => scope.Service.MoveWorkItemAsync(owner.Id, item.Id, Move(WorkItemStatus.InProgress, 0)));

        // Assert
        Assert.Empty(await ReadNotificationsAsync());
        var savedItem = await LoadAsync(item.Id);
        Assert.Equal(WorkItemStatus.Todo, savedItem.Status);
        Assert.Equal(0, savedItem.Position);
        Assert.Equal(1, (await LoadAsync(other.Id)).Position);
    }

    [Fact]
    public async Task MoveWorkItemAsync_DoesNotTouchOtherUsersNotifications()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var item = Item(project.Id, "Görev", WorkItemStatus.Todo, 0);
        var strangerNote = new Notification(stranger.Id, "Başlık", "Mesaj", NotificationType.StatusChanged);
        await SeedAsync(item, strangerNote);
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.MoveWorkItemAsync(owner.Id, item.Id, Move(WorkItemStatus.Done, 0));

        // Assert
        var notifications = await ReadNotificationsAsync();
        Assert.Equal(strangerNote.Id, Assert.Single(notifications, n => n.UserId == stranger.Id).Id);
        Assert.Single(notifications, n => n.UserId == owner.Id);
    }
}
