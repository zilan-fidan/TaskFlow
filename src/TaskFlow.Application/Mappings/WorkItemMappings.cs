using TaskFlow.Application.DTOs.WorkItems;
using TaskFlow.Domain.Entities;

namespace TaskFlow.Application.Mappings;

internal static class WorkItemMappings
{
    public static WorkItemDto ToDto(this WorkItem workItem) =>
        new(
            workItem.Id,
            workItem.ProjectId,
            workItem.Title,
            workItem.Description,
            workItem.Status,
            workItem.Priority,
            workItem.DueAtUtc,
            workItem.Position,
            workItem.CreatedAtUtc,
            workItem.UpdatedAtUtc,
            workItem.CompletedAtUtc);
}
