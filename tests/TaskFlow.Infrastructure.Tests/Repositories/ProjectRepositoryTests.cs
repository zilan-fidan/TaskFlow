using Microsoft.EntityFrameworkCore;
using TaskFlow.Domain.Entities;

namespace TaskFlow.Infrastructure.Tests.Repositories;

public class ProjectRepositoryTests : SqliteDatabaseTestBase
{
    private async Task<Project> SeedProjectAsync(Guid ownerId, string name = "Proje")
    {
        var project = new Project(ownerId, name);
        await using var context = CreateContext();
        context.Projects.Add(project);
        await context.SaveChangesAsync();
        return project;
    }

    [Fact]
    public async Task AddAsync_ThenSaveChanges_PersistsProject()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var project = new Project(owner.Id, "Yeni proje", "Açıklama");

        // Act
        await using (var scope = CreateScope())
        {
            await scope.Projects.AddAsync(project);
            await scope.UnitOfWork.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        var saved = await verifyContext.Projects.SingleAsync();
        Assert.Equal(project.Id, saved.Id);
        Assert.Equal(owner.Id, saved.OwnerId);
        Assert.Equal("Yeni proje", saved.Name);
    }

    [Fact]
    public async Task GetByIdAsync_OwnProject_ReturnsTrackedEntity()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var project = await SeedProjectAsync(owner.Id);
        await using var scope = CreateScope();

        // Act
        var found = await scope.Projects.GetByIdAsync(owner.Id, project.Id);

        // Assert
        Assert.NotNull(found);
        Assert.Equal(project.Id, found.Id);
        Assert.Equal(EntityState.Unchanged, scope.Context.Entry(found).State);
    }

    [Fact]
    public async Task GetByIdAsync_OtherUsersProject_ReturnsNull()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var project = await SeedProjectAsync(owner.Id);
        await using var scope = CreateScope();

        // Act
        var found = await scope.Projects.GetByIdAsync(stranger.Id, project.Id);

        // Assert
        Assert.Null(found);
    }

    [Fact]
    public async Task GetByIdAsync_UnknownProject_ReturnsNull()
    {
        // Arrange
        var owner = await SeedUserAsync();
        await SeedProjectAsync(owner.Id);
        await using var scope = CreateScope();

        // Act
        var found = await scope.Projects.GetByIdAsync(owner.Id, Guid.CreateVersion7());

        // Assert
        Assert.Null(found);
    }

    [Fact]
    public async Task ListByOwnerAsync_ReturnsOnlyOwnProjectsOrderedByCreatedAtThenId()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        var first = new Project(owner.Id, "Birinci");
        var second = new Project(owner.Id, "İkinci");
        var third = new Project(owner.Id, "Üçüncü");
        var foreign = new Project(stranger.Id, "Yabancı");

        // Ters sırada eklenir: sonuç sırası ekleme sırasından değil ORDER BY'dan gelmelidir.
        await using (var seedContext = CreateContext())
        {
            seedContext.Projects.AddRange(third, foreign, second, first);
            await seedContext.SaveChangesAsync();
        }

        var expectedIds = new[] { first, second, third }
            .OrderBy(project => project.CreatedAtUtc)
            .ThenBy(project => project.Id)
            .Select(project => project.Id)
            .ToList();

        await using var scope = CreateScope();

        // Act
        var projects = await scope.Projects.ListByOwnerAsync(owner.Id);

        // Assert
        Assert.Equal(expectedIds, projects.Select(project => project.Id));
        Assert.All(projects, project => Assert.Equal(owner.Id, project.OwnerId));
    }

    [Fact]
    public async Task ListByOwnerAsync_UserWithoutProjects_ReturnsEmptyList()
    {
        // Arrange
        var owner = await SeedUserAsync("owner@example.com");
        var stranger = await SeedUserAsync("stranger@example.com");
        await SeedProjectAsync(owner.Id);
        await using var scope = CreateScope();

        // Act
        var projects = await scope.Projects.ListByOwnerAsync(stranger.Id);

        // Assert
        Assert.Empty(projects);
    }

    [Fact]
    public async Task UpdateTrackedProject_ThenSaveChanges_PersistsChanges()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var project = await SeedProjectAsync(owner.Id);

        // Act
        await using (var scope = CreateScope())
        {
            var tracked = await scope.Projects.GetByIdAsync(owner.Id, project.Id);
            tracked!.Update("Güncel ad", "Güncel açıklama");
            await scope.UnitOfWork.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        var saved = await verifyContext.Projects.SingleAsync();
        Assert.Equal("Güncel ad", saved.Name);
        Assert.Equal("Güncel açıklama", saved.Description);
    }

    [Fact]
    public async Task Remove_ThenSaveChanges_DeletesProjectAndItsWorkItems()
    {
        // Arrange
        var owner = await SeedUserAsync();
        var project = await SeedProjectAsync(owner.Id);
        await using (var seedContext = CreateContext())
        {
            seedContext.WorkItems.Add(new WorkItem(project.Id, "Görev"));
            await seedContext.SaveChangesAsync();
        }

        // Act
        await using (var scope = CreateScope())
        {
            var tracked = await scope.Projects.GetByIdAsync(owner.Id, project.Id);
            scope.Projects.Remove(tracked!);
            await scope.UnitOfWork.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(0, await verifyContext.Projects.CountAsync());
        Assert.Equal(0, await verifyContext.WorkItems.CountAsync());
    }
}
