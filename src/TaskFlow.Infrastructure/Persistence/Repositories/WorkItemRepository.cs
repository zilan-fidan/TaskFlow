using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Domain.Entities;

namespace TaskFlow.Infrastructure.Persistence.Repositories;

/// <summary>
/// Görevlerde OwnerId alanı yoktur; sahiplik, görevin bağlı olduğu projenin OwnerId değeriyle
/// bir alt sorgu (EXISTS) üzerinden kontrol edilir. Sorgu kökü WorkItems olduğu için
/// dönen görevler izlenir.
/// </summary>
public sealed class WorkItemRepository : IWorkItemRepository
{
    private readonly TaskFlowDbContext _context;

    public WorkItemRepository(TaskFlowDbContext context)
    {
        _context = context;
    }

    public Task<WorkItem?> GetByIdAsync(Guid ownerId, Guid workItemId, CancellationToken cancellationToken = default) =>
        OwnedBy(ownerId)
            .SingleOrDefaultAsync(workItem => workItem.Id == workItemId, cancellationToken);

    public async Task<IReadOnlyList<WorkItem>> ListByProjectAsync(
        Guid ownerId,
        Guid projectId,
        CancellationToken cancellationToken = default) =>
        await OwnedBy(ownerId)
            .Where(workItem => workItem.ProjectId == projectId)
            .OrderBy(workItem => workItem.Status)
            .ThenBy(workItem => workItem.Position)
            .ThenBy(workItem => workItem.Id)
            .ToListAsync(cancellationToken);

    /// <summary>Proje bazında gruplu ve her projede Kanban düzeninde sıralı döner.</summary>
    public async Task<IReadOnlyList<WorkItem>> ListByOwnerAsync(Guid ownerId, CancellationToken cancellationToken = default) =>
        await OwnedBy(ownerId)
            .OrderBy(workItem => workItem.ProjectId)
            .ThenBy(workItem => workItem.Status)
            .ThenBy(workItem => workItem.Position)
            .ThenBy(workItem => workItem.Id)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(WorkItem workItem, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        await _context.WorkItems.AddAsync(workItem, cancellationToken);
    }

    public void Remove(WorkItem workItem)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        _context.WorkItems.Remove(workItem);
    }

    private IQueryable<WorkItem> OwnedBy(Guid ownerId) =>
        _context.WorkItems.Where(workItem =>
            _context.Projects.Any(project => project.Id == workItem.ProjectId && project.OwnerId == ownerId));
}
