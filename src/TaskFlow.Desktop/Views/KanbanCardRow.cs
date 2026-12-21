using TaskFlow.Application.DTOs.WorkItems;
using TaskFlow.Desktop.Ui;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Desktop.Views;

/// <summary>
/// Kanban kartının verisi; servisin döndürdüğü panodan her seferinde yeniden oluşturulur ve kalıcı kaynak
/// olarak kullanılmaz. <see cref="Id"/> ve <see cref="ProjectId"/> kartta gösterilmez.
/// <see cref="IndexInColumn"/>, panodaki sütun sırasıdır (TileView bu alana göre sıralar).
/// </summary>
public sealed class KanbanCardRow
{
    private const int DescriptionPreviewLength = 110;

    public required Guid Id { get; init; }
    public required Guid ProjectId { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public required string DescriptionPreview { get; init; }
    public required WorkItemStatus Status { get; init; }
    public required int IndexInColumn { get; init; }
    public required WorkItemPriority Priority { get; init; }
    public required string PriorityText { get; init; }
    public DateTime? DueAtUtc { get; init; }
    public required string DueText { get; init; }

    /// <summary>Tamamlanmamış ve teslim tarihi geçmiş (pano yüklendiği ana göre).</summary>
    public required bool IsOverdue { get; init; }

    public static KanbanCardRow From(WorkItemDto item, int indexInColumn, DateTime nowUtc)
    {
        var isOverdue = item.Status != WorkItemStatus.Done
            && item.DueAtUtc is { } due
            && DateTime.SpecifyKind(due, DateTimeKind.Utc) < nowUtc;

        return new KanbanCardRow
        {
            Id = item.Id,
            ProjectId = item.ProjectId,
            Title = item.Title,
            Description = item.Description,
            DescriptionPreview = ToPreview(item.Description),
            Status = item.Status,
            IndexInColumn = indexInColumn,
            Priority = item.Priority,
            PriorityText = DisplayNames.Priority(item.Priority),
            DueAtUtc = item.DueAtUtc,
            DueText = item.DueAtUtc is { } dueAt
                ? (isOverdue ? "Gecikti · " : "Teslim: ") + UiFormats.LocalDateTime(dueAt)
                : string.Empty,
            IsOverdue = isOverdue
        };
    }

    private static string ToPreview(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var singleLine = string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return singleLine.Length <= DescriptionPreviewLength
            ? singleLine
            : singleLine[..DescriptionPreviewLength].TrimEnd() + "…";
    }
}
