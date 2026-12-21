using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;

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

    public async Task<IReadOnlyList<DueWorkItemReadModel>> ListDueBetweenAsync(
        Guid ownerId,
        DateTime startUtc,
        DateTime endExclusiveUtc,
        Guid? projectId = null,
        CancellationToken cancellationToken = default)
    {
        // Tek sorgu: görevler sahip projelerle birleştirilir, tarih aralığı ve sıralama veritabanında uygulanır.
        var query =
            from workItem in _context.WorkItems.AsNoTracking()
            join project in _context.Projects.AsNoTracking() on workItem.ProjectId equals project.Id
            where project.OwnerId == ownerId
                && workItem.DueAtUtc != null
                && workItem.DueAtUtc >= startUtc
                && workItem.DueAtUtc < endExclusiveUtc
            select new { workItem, project.Name };

        if (projectId is { } filterProjectId)
        {
            query = query.Where(row => row.workItem.ProjectId == filterProjectId);
        }

        return await query
            .OrderBy(row => row.workItem.DueAtUtc)
            .ThenBy(row => row.workItem.Id)
            .Select(row => new DueWorkItemReadModel(
                row.workItem.Id,
                row.workItem.ProjectId,
                row.Name,
                row.workItem.Title,
                row.workItem.Status,
                row.workItem.Priority,
                row.workItem.DueAtUtc!.Value))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DueWorkItemReadModel>> ListOpenDueOnOrBeforeAsync(
        Guid ownerId,
        DateTime dueOnOrBeforeUtc,
        CancellationToken cancellationToken = default) =>
        await (
            from workItem in _context.WorkItems.AsNoTracking()
            join project in _context.Projects.AsNoTracking() on workItem.ProjectId equals project.Id
            where project.OwnerId == ownerId
                && workItem.Status != WorkItemStatus.Done
                && workItem.DueAtUtc != null
                && workItem.DueAtUtc <= dueOnOrBeforeUtc
            orderby workItem.DueAtUtc, workItem.Id
            select new DueWorkItemReadModel(
                workItem.Id,
                workItem.ProjectId,
                project.Name,
                workItem.Title,
                workItem.Status,
                workItem.Priority,
                workItem.DueAtUtc!.Value))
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
