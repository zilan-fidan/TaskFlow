using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.DTOs.WorkItems;

/// <summary>
/// Görevin düzenlenebilir alanlarının tamamını değiştirir: boş açıklama ve null bitiş tarihi
/// mevcut değeri temizler. Durum ve sıra bu istekle değişmez.
/// <see cref="DueAtUtc"/> Utc veya Local türünde olmalıdır; Unspecified reddedilir.
/// </summary>
public sealed record UpdateWorkItemRequest
{
    public required string Title { get; init; }
    public string? Description { get; init; }
    public required WorkItemPriority Priority { get; init; }
    public DateTime? DueAtUtc { get; init; }
}
