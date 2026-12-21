using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Dashboard;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Application.Interfaces.Services;

namespace TaskFlow.Application.Services;

/// <summary>
/// Salt okunur Dashboard servisi; IUnitOfWork bağımlılığı yoktur. Sayımlar veritabanında yapılır ve
/// proje sayısından bağımsız olarak sabit sayıda (4) sorgu çalışır.
/// </summary>
public sealed class DashboardService : IDashboardService
{
    public static readonly TimeSpan DueSoonWindow = TimeSpan.FromHours(24);
    public static readonly TimeSpan UpcomingWindow = TimeSpan.FromDays(7);
    public const int UpcomingLimit = 5;

    private readonly IDashboardReadRepository _dashboard;
    private readonly INotificationRepository _notifications;
    private readonly TimeProvider _timeProvider;

    public DashboardService(
        IDashboardReadRepository dashboard,
        INotificationRepository notifications,
        TimeProvider timeProvider)
    {
        _dashboard = dashboard;
        _notifications = notifications;
        _timeProvider = timeProvider;
    }

    public async Task<ServiceResult<DashboardSummaryDto>> GetSummaryAsync(
        Guid ownerId,
        CancellationToken cancellationToken = default)
    {
        if (ownerId == Guid.Empty)
        {
            return ServiceResult<DashboardSummaryDto>.InvalidInput("Kullanıcı kimliği geçersiz.");
        }

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        // Aynı DbContext eşzamanlı sorgu desteklemediği için sorgular sırayla çalıştırılır.
        var projectCounts = await _dashboard.GetProjectWorkItemCountsAsync(ownerId, cancellationToken);
        var deadlineCounts = await _dashboard.GetDeadlineCountsAsync(ownerId, nowUtc, nowUtc + DueSoonWindow, cancellationToken);
        var upcoming = await _dashboard.ListUpcomingAsync(ownerId, nowUtc, nowUtc + UpcomingWindow, UpcomingLimit, cancellationToken);
        var unreadCount = await _notifications.CountUnreadAsync(ownerId, cancellationToken);

        // Proje başına bir satır: toplamlar veritabanında hesaplanmış sayıların toplamıdır.
        var total = projectCounts.Sum(project => project.TotalCount);
        var done = projectCounts.Sum(project => project.DoneCount);

        var summary = new DashboardSummaryDto(
            TotalProjects: projectCounts.Count,
            TotalWorkItems: total,
            TodoCount: projectCounts.Sum(project => project.TodoCount),
            InProgressCount: projectCounts.Sum(project => project.InProgressCount),
            DoneCount: done,
            OverdueCount: deadlineCounts.OverdueCount,
            DueSoonCount: deadlineCounts.DueSoonCount,
            CompletionRate: CompletionRate(done, total),
            UnreadNotificationCount: unreadCount,
            ProjectProgress: projectCounts
                .Select(project => new ProjectProgressDto(
                    project.ProjectId,
                    project.ProjectName,
                    project.TotalCount,
                    project.DoneCount,
                    CompletionRate(project.DoneCount, project.TotalCount)))
                .ToList(),
            UpcomingWorkItems: upcoming
                .Select(item => new UpcomingWorkItemDto(
                    item.WorkItemId,
                    item.ProjectId,
                    item.ProjectName,
                    item.Title,
                    item.Status,
                    item.Priority,
                    item.DueAtUtc))
                .ToList());

        return ServiceResult<DashboardSummaryDto>.Success(summary);
    }

    private static double CompletionRate(int done, int total) =>
        total == 0 ? 0 : (double)done / total * 100;
}
