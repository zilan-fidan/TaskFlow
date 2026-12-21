namespace TaskFlow.Application.DTOs.Kanban;

/// <summary>
/// Projenin Kanban panosu. Her <see cref="Domain.Enums.WorkItemStatus"/> değeri için,
/// görevi olmasa bile bir sütun içerir; sütunlar enum değerine göre sıralıdır.
/// </summary>
public sealed record KanbanBoardDto(Guid ProjectId, string ProjectName, IReadOnlyList<KanbanColumnDto> Columns);
