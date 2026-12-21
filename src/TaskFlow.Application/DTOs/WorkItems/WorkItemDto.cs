using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.DTOs.WorkItems;

public sealed record WorkItemDto(
    Guid Id,
    Guid ProjectId,
    string Title,
    string? Description,
    WorkItemStatus Status,
    WorkItemPriority Priority,
    DateTime? DueAtUtc,
    int Position,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    DateTime? CompletedAtUtc);
