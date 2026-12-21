using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Projects;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Application.Services;
using TaskFlow.Domain.Entities;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Persistence.Repositories;

namespace TaskFlow.Infrastructure.Tests.Services;

public class ProjectServiceTests : SqliteDatabaseTestBase
{
    /// <summary>EfUnitOfWork'ü sarar; SaveChangesAsync çağrılarını sayar veya hata fırlatır.</summary>
    private sealed class TrackingUnitOfWork(IUnitOfWork inner) : IUnitOfWork
    {
        public int SaveCount { get; private set; }
        public Exception? FailWith { get; init; }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveCount++;
            return FailWith is null ? inner.SaveChangesAsync(cancellationToken) : throw FailWith;
        }
    }

    private sealed class ServiceScope : IAsyncDisposable
    {
        public required TaskFlowDbContext Context { get; init; }
        public required TrackingUnitOfWork UnitOfWork { get; init; }
        public required ProjectService Service { get; init; }

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private ServiceScope CreateServiceScope(Exception? saveFailure = null)
    {
        var context = CreateContext();
        var unitOfWork = new TrackingUnitOfWork(new EfUnitOfWork(context)) { FailWith = saveFailure };
        var service = new ProjectService(new ProjectRepository(context), new UserAccountRepository(context), unitOfWork);
        return new ServiceScope { Context = context, UnitOfWork = unitOfWork, Service = service };
    }

    private static CreateProjectRequest Create(string name = "TaskFlow", string? description = "Açıklama") =>
        new() { Name = name, Description = description };

    private static UpdateProjectRequest Update(string name, string? description = null) =>
        new() { Name = name, Description = description };

    private async Task<ProjectDto> CreateProjectAsync(Guid ownerId, string name = "TaskFlow", string? description = "Açıklama")
    {
        await using var scope = CreateServiceScope();
        var result = await scope.Service.CreateProjectAsync(ownerId, Create(name, description));
        Assert.True(result.IsSuccess);
        return result.Value!;
    }

    private async Task<Project> LoadProjectAsync(Guid projectId)
    {
        await using var context = CreateContext();
        return await context.Projects.SingleAsync(project => project.Id == projectId);
    }

    // Create

    [Fact]
    public async Task CreateProjectAsync_WithValidInput_PersistsAndReturnsDto()
    {
        // Arrange
        var owner = await SeedUserAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.CreateProjectAsync(owner.Id, Create("  TaskFlow  ", "  Kanban  "));

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Null(result.ErrorMessage);
        var dto = result.Value!;
        Assert.NotEqual(Guid.Empty, dto.Id);
        Assert.Equal("TaskFlow", dto.Name);
        Assert.Equal("Kanban", dto.Description);
        Assert.Equal(DateTimeKind.Utc, dto.CreatedAtUtc.Kind);
        Assert.Equal(dto.CreatedAtUtc, dto.UpdatedAtUtc);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);

        var saved = await LoadProjectAsync(dto.Id);
        Assert.Equal(owner.Id, saved.OwnerId);
        Assert.Equal("TaskFlow", saved.Name);
        Assert.Equal("Kanban", saved.Description);
    }

    [Fact]
    public async Task CreateProjectAsync_WithMaximumLengths_Succeeds()
    {
        // Arrange
        var owner = await SeedUserAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.CreateProjectAsync(
            owner.Id,
            Create(new string('a', Project.MaxNameLength), new string('b', Project.MaxDescriptionLength)));

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
    }

    [Fact]
    public async Task CreateProjectAsync_WithUnknownOwner_ReturnsNotFoundAndSavesNothing()
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.CreateProjectAsync(Guid.CreateVersion7(), Create());

        // Assert
        Assert.Equal(ServiceResultStatus.NotFound, result.Status);
        Assert.Null(result.Value);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        await using var verifyContext = CreateContext();
        Assert.Equal(0, await verifyContext.Projects.CountAsync());
    }

    [Fact]
    public async Task CreateProjectAsync_WithEmptyOwnerId_ReturnsInvalidInput()
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.CreateProjectAsync(Guid.Empty, Create());

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, result.Status);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
    }

    public static TheoryData<string, string?> InvalidProjectTexts => new()
    {
        { "", null },
        { "   ", "Açıklama" },
        { new string('a', Project.MaxNameLength + 1), null },
        { "   " + new string('a', Project.MaxNameLength + 1), null },
        { "TaskFlow", new string('b', Project.MaxDescriptionLength + 1) }
    };

    [Theory]
    [MemberData(nameof(InvalidProjectTexts))]
    public async Task CreateProjectAsync_WithInvalidText_ReturnsInvalidInputAndSavesNothing(string name, string? description)
    {
        // Arrange
        var owner = await SeedUserAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.CreateProjectAsync(owner.Id, Create(name, description));

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Null(result.Value);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        await using var verifyContext = CreateContext();
        Assert.Equal(0, await verifyContext.Projects.CountAsync());
    }

    // Get

    [Fact]
    public async Task GetProjectAsync_OwnProject_ReturnsDto()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var created = await CreateProjectAsync(owner.Id);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetProjectAsync(owner.Id, created.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(created, result.Value);
    }

    [Fact]
    public async Task GetProjectAsync_OtherUsersAndUnknownProject_ReturnIdenticalNotFound()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var project = await CreateProjectAsync(owner.Id);
        await using var scope = CreateServiceScope();

        // Act
        var foreign = await scope.Service.GetProjectAsync(stranger.Id, project.Id);
        var unknown = await scope.Service.GetProjectAsync(stranger.Id, Guid.CreateVersion7());

        // Assert
        Assert.Equal(ServiceResultStatus.NotFound, foreign.Status);
        Assert.Equal(unknown.Status, foreign.Status);
        Assert.Equal(unknown.ErrorMessage, foreign.ErrorMessage);
        Assert.Null(foreign.Value);
    }

    [Fact]
    public async Task GetProjectAsync_WithEmptyIds_ReturnsInvalidInput()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var project = await CreateProjectAsync(owner.Id);
        await using var scope = CreateServiceScope();

        // Act
        var emptyOwner = await scope.Service.GetProjectAsync(Guid.Empty, project.Id);
        var emptyProject = await scope.Service.GetProjectAsync(owner.Id, Guid.Empty);

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyOwner.Status);
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyProject.Status);
    }

    [Fact]
    public async Task GetProjectsAsync_ReturnsOnlyOwnProjectsInCreationOrder()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var first = await CreateProjectAsync(owner.Id, "Birinci");
        await CreateProjectAsync(stranger.Id, "Yabancı");
        var second = await CreateProjectAsync(owner.Id, "İkinci");

        var expectedIds = new[] { first, second }
            .OrderBy(project => project.CreatedAtUtc)
            .ThenBy(project => project.Id)
            .Select(project => project.Id);

        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetProjectsAsync(owner.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(expectedIds, result.Value!.Select(project => project.Id));
    }

    [Fact]
    public async Task GetProjectsAsync_UserWithoutProjects_ReturnsEmptyList()
    {
        // Arrange
        var owner = await SeedUserAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetProjectsAsync(owner.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Empty(result.Value!);
    }

    [Fact]
    public async Task GetProjectsAsync_WithEmptyOwnerId_ReturnsInvalidInput()
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GetProjectsAsync(Guid.Empty);

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, result.Status);
        Assert.Null(result.Value);
    }

    // Update

    [Fact]
    public async Task UpdateProjectAsync_WithValidInput_PersistsChanges()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var created = await CreateProjectAsync(owner.Id);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.UpdateProjectAsync(owner.Id, created.Id, Update("  Yeni ad ", "  Yeni açıklama "));

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal("Yeni ad", result.Value!.Name);
        Assert.Equal("Yeni açıklama", result.Value.Description);
        Assert.Equal(created.CreatedAtUtc, result.Value.CreatedAtUtc);
        Assert.True(result.Value.UpdatedAtUtc >= created.UpdatedAtUtc);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);

        var saved = await LoadProjectAsync(created.Id);
        Assert.Equal("Yeni ad", saved.Name);
        Assert.Equal("Yeni açıklama", saved.Description);
    }

    [Fact]
    public async Task UpdateProjectAsync_WithEmptyDescription_ClearsDescription()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var created = await CreateProjectAsync(owner.Id);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.UpdateProjectAsync(owner.Id, created.Id, Update("TaskFlow", "   "));

        // Assert
        Assert.Null(result.Value!.Description);
        Assert.Null((await LoadProjectAsync(created.Id)).Description);
    }

    [Fact]
    public async Task UpdateProjectAsync_WithSameValues_KeepsUpdatedAtUtc()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var created = await CreateProjectAsync(owner.Id, "TaskFlow", "Açıklama");
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.UpdateProjectAsync(owner.Id, created.Id, Update(" TaskFlow ", " Açıklama "));

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(created.UpdatedAtUtc, result.Value!.UpdatedAtUtc);
        Assert.Equal(created.UpdatedAtUtc, (await LoadProjectAsync(created.Id)).UpdatedAtUtc);
    }

    [Theory]
    [MemberData(nameof(InvalidProjectTexts))]
    public async Task UpdateProjectAsync_WithInvalidText_ReturnsInvalidInputAndKeepsData(string name, string? description)
    {
        // Arrange
        var owner = await SeedUserAsync();
        var created = await CreateProjectAsync(owner.Id, "TaskFlow", "Açıklama");
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.UpdateProjectAsync(owner.Id, created.Id, Update(name, description));

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, result.Status);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        var saved = await LoadProjectAsync(created.Id);
        Assert.Equal("TaskFlow", saved.Name);
        Assert.Equal("Açıklama", saved.Description);
        Assert.Equal(created.UpdatedAtUtc, saved.UpdatedAtUtc);
    }

    [Fact]
    public async Task UpdateProjectAsync_OtherUsersProject_ReturnsNotFoundAndKeepsData()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var created = await CreateProjectAsync(owner.Id, "TaskFlow");
        await using var scope = CreateServiceScope();

        // Act
        var foreign = await scope.Service.UpdateProjectAsync(stranger.Id, created.Id, Update("Ele geçirildi"));
        var unknown = await scope.Service.UpdateProjectAsync(stranger.Id, Guid.CreateVersion7(), Update("Ele geçirildi"));

        // Assert
        Assert.Equal(ServiceResultStatus.NotFound, foreign.Status);
        Assert.Equal(unknown.ErrorMessage, foreign.ErrorMessage);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        Assert.Equal("TaskFlow", (await LoadProjectAsync(created.Id)).Name);
    }

    [Fact]
    public async Task UpdateProjectAsync_WithEmptyIds_ReturnsInvalidInput()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var created = await CreateProjectAsync(owner.Id);
        await using var scope = CreateServiceScope();

        // Act
        var emptyOwner = await scope.Service.UpdateProjectAsync(Guid.Empty, created.Id, Update("Ad"));
        var emptyProject = await scope.Service.UpdateProjectAsync(owner.Id, Guid.Empty, Update("Ad"));

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyOwner.Status);
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyProject.Status);
    }

    // Delete

    [Fact]
    public async Task DeleteProjectAsync_OwnProject_DeletesProjectAndWorkItems()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var created = await CreateProjectAsync(owner.Id);
        await using (var seedContext = CreateContext())
        {
            seedContext.WorkItems.Add(new WorkItem(created.Id, "Görev"));
            await seedContext.SaveChangesAsync();
        }
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.DeleteProjectAsync(owner.Id, created.Id);

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);
        await using var verifyContext = CreateContext();
        Assert.Equal(0, await verifyContext.Projects.CountAsync());
        Assert.Equal(0, await verifyContext.WorkItems.CountAsync());
    }

    [Fact]
    public async Task DeleteProjectAsync_OtherUsersAndUnknownProject_ReturnNotFoundAndKeepData()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var created = await CreateProjectAsync(owner.Id);
        await using var scope = CreateServiceScope();

        // Act
        var foreign = await scope.Service.DeleteProjectAsync(stranger.Id, created.Id);
        var unknown = await scope.Service.DeleteProjectAsync(owner.Id, Guid.CreateVersion7());

        // Assert
        Assert.Equal(ServiceResultStatus.NotFound, foreign.Status);
        Assert.Equal(ServiceResultStatus.NotFound, unknown.Status);
        Assert.Equal(unknown.ErrorMessage, foreign.ErrorMessage);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        await using var verifyContext = CreateContext();
        Assert.Equal(1, await verifyContext.Projects.CountAsync());
    }

    [Fact]
    public async Task DeleteProjectAsync_WithEmptyIds_ReturnsInvalidInput()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var created = await CreateProjectAsync(owner.Id);
        await using var scope = CreateServiceScope();

        // Act
        var emptyOwner = await scope.Service.DeleteProjectAsync(Guid.Empty, created.Id);
        var emptyProject = await scope.Service.DeleteProjectAsync(owner.Id, Guid.Empty);

        // Assert
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyOwner.Status);
        Assert.Equal(ServiceResultStatus.InvalidInput, emptyProject.Status);
        await using var verifyContext = CreateContext();
        Assert.Equal(1, await verifyContext.Projects.CountAsync());
    }

    // Errors and cancellation

    [Fact]
    public async Task CreateProjectAsync_WhenSaveFails_PropagatesException()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var failure = new DbUpdateException("Beklenmeyen veritabanı hatası");
        await using var scope = CreateServiceScope(saveFailure: failure);

        // Act
        var exception = await Assert.ThrowsAsync<DbUpdateException>(
            () => scope.Service.CreateProjectAsync(owner.Id, Create()));

        // Assert
        Assert.Same(failure, exception);
    }

    [Fact]
    public async Task DeleteProjectAsync_WhenSaveFails_PropagatesExceptionAndKeepsData()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var created = await CreateProjectAsync(owner.Id);
        await using var scope = CreateServiceScope(saveFailure: new DbUpdateException("Beklenmeyen veritabanı hatası"));

        // Act
        await Assert.ThrowsAsync<DbUpdateException>(() => scope.Service.DeleteProjectAsync(owner.Id, created.Id));

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(1, await verifyContext.Projects.CountAsync());
    }

    [Fact]
    public async Task Operations_WithCanceledToken_ThrowOperationCanceled()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var created = await CreateProjectAsync(owner.Id);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await using var scope = CreateServiceScope();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.CreateProjectAsync(owner.Id, Create("Yeni"), cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.GetProjectAsync(owner.Id, created.Id, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.GetProjectsAsync(owner.Id, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.UpdateProjectAsync(owner.Id, created.Id, Update("Yeni"), cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.DeleteProjectAsync(owner.Id, created.Id, cancellation.Token));

        await using var verifyContext = CreateContext();
        var saved = await verifyContext.Projects.SingleAsync();
        Assert.Equal("TaskFlow", saved.Name);
    }
}
