using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.DTOs.Calendar;

/// <summary>Takvimde bitiş tarihine yerleştirilen görev. <see cref="DueAtUtc"/> her zaman UTC'dir.</summary>
public sealed record CalendarEventDto(
    Guid WorkItemId,
    Guid ProjectId,
    string ProjectName,
    string Title,
    WorkItemStatus Status,
    WorkItemPriority Priority,
    DateTime DueAtUtc);
