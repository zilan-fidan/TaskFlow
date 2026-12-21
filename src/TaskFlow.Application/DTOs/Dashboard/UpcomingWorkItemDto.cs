using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.DTOs.Dashboard;

public sealed record UpcomingWorkItemDto(
    Guid WorkItemId,
    Guid ProjectId,
    string ProjectName,
    string Title,
    WorkItemStatus Status,
    WorkItemPriority Priority,
    DateTime DueAtUtc);
