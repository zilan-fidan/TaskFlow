using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.DTOs.WorkItems;

/// <summary>
/// Yeni görev isteği. Durum (Todo) ve sıra (Position) servis tarafından belirlenir.
/// <see cref="DueAtUtc"/> Utc veya Local türünde olmalıdır; Local değerler UTC'ye çevrilir, Unspecified reddedilir.
/// </summary>
public sealed record CreateWorkItemRequest
{
    public required Guid ProjectId { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public WorkItemPriority Priority { get; init; } = WorkItemPriority.Medium;
    public DateTime? DueAtUtc { get; init; }
}
