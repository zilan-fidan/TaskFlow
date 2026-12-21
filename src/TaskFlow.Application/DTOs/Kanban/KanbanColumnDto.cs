using TaskFlow.Application.DTOs.WorkItems;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.DTOs.Kanban;

/// <summary>Bir durum sütunu; görevler Position, eşitlikte Id sırasındadır.</summary>
public sealed record KanbanColumnDto(WorkItemStatus Status, IReadOnlyList<WorkItemDto> WorkItems);
