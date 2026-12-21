using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Infrastructure.Persistence.Repositories;

/// <summary>Dashboard istatistikleri; her metot tek bir SQL sorgusu çalıştırır ve hiçbir entity izlenmez.</summary>
public sealed class DashboardReadRepository : IDashboardReadRepository
{
    private readonly TaskFlowDbContext _context;

    public DashboardReadRepository(TaskFlowDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<ProjectWorkItemCountsReadModel>> GetProjectWorkItemCountsAsync(
        Guid ownerId,
        CancellationToken cancellationToken = default)
    {
        var workItems = _context.WorkItems.AsNoTracking();

        // İlişkili alt sorgular tek SELECT içinde çalışır; görevsiz projeler 0 sayılarla döner.
        return await _context.Projects
            .AsNoTracking()
            .Where(project => project.OwnerId == ownerId)
            .OrderBy(project => project.CreatedAtUtc)
            .ThenBy(project => project.Id)
            .Select(project => new ProjectWorkItemCountsReadModel(
                project.Id,
                project.Name,
                workItems.Count(item => item.ProjectId == project.Id),
                workItems.Count(item => item.ProjectId == project.Id && item.Status == WorkItemStatus.Todo),
                workItems.Count(item => item.ProjectId == project.Id && item.Status == WorkItemStatus.InProgress),
                workItems.Count(item => item.ProjectId == project.Id && item.Status == WorkItemStatus.Done)))
            .ToListAsync(cancellationToken);
    }

    public async Task<DeadlineCountsReadModel> GetDeadlineCountsAsync(
        Guid ownerId,
        DateTime nowUtc,
        DateTime dueSoonEndUtc,
        CancellationToken cancellationToken = default)
    {
        var counts = await OpenDatedWorkItems(ownerId)
            .Where(item => item.DueAtUtc <= dueSoonEndUtc)
            .GroupBy(_ => 1)
            .Select(group => new DeadlineCountsReadModel(
                group.Count(item => item.DueAtUtc <= nowUtc),
                group.Count(item => item.DueAtUtc > nowUtc)))
            .SingleOrDefaultAsync(cancellationToken);

        return counts ?? new DeadlineCountsReadModel(0, 0);
    }

    public async Task<IReadOnlyList<DueWorkItemReadModel>> ListUpcomingAsync(
        Guid ownerId,
        DateTime afterUtc,
        DateTime untilUtc,
        int take,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(take);

        return await (
            from item in OpenDatedWorkItems(ownerId)
            join project in _context.Projects.AsNoTracking() on item.ProjectId equals project.Id
            where item.DueAtUtc > afterUtc && item.DueAtUtc <= untilUtc
            orderby item.DueAtUtc, item.Id
            select new DueWorkItemReadModel(
                item.Id,
                item.ProjectId,
                project.Name,
                item.Title,
                item.Status,
                item.Priority,
                item.DueAtUtc!.Value))
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Kullanıcının projelerine ait, Done olmayan ve teslim tarihi olan görevler.</summary>
    private IQueryable<Domain.Entities.WorkItem> OpenDatedWorkItems(Guid ownerId) =>
        _context.WorkItems
            .AsNoTracking()
            .Where(item => item.Status != WorkItemStatus.Done
                && item.DueAtUtc != null
                && _context.Projects.Any(project => project.Id == item.ProjectId && project.OwnerId == ownerId));
}
