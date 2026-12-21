using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Domain.Entities;

namespace TaskFlow.Infrastructure.Persistence.Repositories;

public sealed class ProjectRepository : IProjectRepository
{
    private readonly TaskFlowDbContext _context;

    public ProjectRepository(TaskFlowDbContext context)
    {
        _context = context;
    }

    public Task<Project?> GetByIdAsync(Guid ownerId, Guid projectId, CancellationToken cancellationToken = default) =>
        _context.Projects
            .SingleOrDefaultAsync(
                project => project.Id == projectId && project.OwnerId == ownerId,
                cancellationToken);

    public async Task<IReadOnlyList<Project>> ListByOwnerAsync(Guid ownerId, CancellationToken cancellationToken = default) =>
        await _context.Projects
            .Where(project => project.OwnerId == ownerId)
            .OrderBy(project => project.CreatedAtUtc)
            .ThenBy(project => project.Id)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(Project project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        await _context.Projects.AddAsync(project, cancellationToken);
    }

    public void Remove(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        _context.Projects.Remove(project);
    }
}
