namespace TaskFlow.Application.DTOs.Dashboard;

/// <summary>
/// Kullanıcının Dashboard özeti. <see cref="CompletionRate"/> = DoneCount / TotalWorkItems * 100 (görev yoksa 0);
/// değer yuvarlanmaz, gösterim biçimi arayüze bırakılır.
/// </summary>
public sealed record DashboardSummaryDto(
    int TotalProjects,
    int TotalWorkItems,
    int TodoCount,
    int InProgressCount,
    int DoneCount,
    int OverdueCount,
    int DueSoonCount,
    double CompletionRate,
    int UnreadNotificationCount,
    IReadOnlyList<ProjectProgressDto> ProjectProgress,
    IReadOnlyList<UpcomingWorkItemDto> UpcomingWorkItems);
