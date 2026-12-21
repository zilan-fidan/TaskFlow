using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.WorkItems;
using TaskFlow.Desktop.Ui;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Desktop.Views;

/// <summary>
/// Görev tablosunun satırı. Kimlikler yalnızca seçili görevi servise iletmek ve filtrelemek için tutulur;
/// tabloda sütunları yoktur. Metin sütunları gösterim içindir, sıralama alttaki değerlerle yapılır.
/// </summary>
public sealed class WorkItemRow
{
    private const string MissingValue = "—";

    public required Guid Id { get; init; }
    public required Guid ProjectId { get; init; }
    public required string ProjectName { get; init; }
    public required string Title { get; init; }

    /// <summary>Arama ve düzenleme formu için tam açıklama (tabloda gösterilmez).</summary>
    public string? Description { get; init; }

    public required WorkItemStatus Status { get; init; }
    public required string StatusText { get; init; }
    public required WorkItemPriority Priority { get; init; }
    public required string PriorityText { get; init; }
    public DateTime? DueAtUtc { get; init; }
    public required string DueAt { get; init; }
    public required DateTime UpdatedAtUtc { get; init; }
    public required string UpdatedAt { get; init; }

    /// <summary>Tamamlanmamış ve teslim tarihi geçmiş (yükleme anına göre).</summary>
    public required bool IsOverdue { get; init; }

    /// <param name="projectNames">Kullanıcının projeleri; tek seferde yüklenir, görev başına sorgu yapılmaz.</param>
    public static WorkItemRow From(WorkItemDto item, IReadOnlyDictionary<Guid, string> projectNames, DateTime nowUtc) => new()
    {
        Id = item.Id,
        ProjectId = item.ProjectId,
        ProjectName = projectNames.TryGetValue(item.ProjectId, out var name) ? name : MissingValue,
        Title = item.Title,
        Description = item.Description,
        Status = item.Status,
        StatusText = item.Status.ToTurkish(),
        Priority = item.Priority,
        PriorityText = DisplayNames.Priority(item.Priority),
        DueAtUtc = item.DueAtUtc,
        DueAt = item.DueAtUtc is { } due ? UiFormats.LocalDateTime(due) : MissingValue,
        UpdatedAtUtc = item.UpdatedAtUtc,
        UpdatedAt = UiFormats.LocalDateTime(item.UpdatedAtUtc),
        IsOverdue = item.Status != WorkItemStatus.Done
            && item.DueAtUtc is { } dueAt
            && DateTime.SpecifyKind(dueAt, DateTimeKind.Utc) < nowUtc
    };
}
