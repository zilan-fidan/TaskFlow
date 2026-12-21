using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Domain.Entities;

namespace TaskFlow.AiSmokeTest;

/// <summary>
/// Tek bir yapay projeyi bellekte tutar; veritabanına bağlanmaz. Yalnızca sahiplik kontrollü okuma desteklenir.
/// </summary>
internal sealed class InMemoryProjectRepository : IProjectRepository
{
    private readonly Project _project;

    public InMemoryProjectRepository(Project project)
    {
        _project = project;
    }

    public Task<Project?> GetByIdAsync(Guid ownerId, Guid projectId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var match = _project.OwnerId == ownerId && _project.Id == projectId ? _project : null;
        return Task.FromResult(match);
    }

    public Task<IReadOnlyList<Project>> ListByOwnerAsync(Guid ownerId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Smoke test aracı yalnızca okuma yapar.");

    public Task AddAsync(Project project, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Smoke test aracı veri kaydetmez.");

    public void Remove(Project project) =>
        throw new NotSupportedException("Smoke test aracı veri silmez.");
}
