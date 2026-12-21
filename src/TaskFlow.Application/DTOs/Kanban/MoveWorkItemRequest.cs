using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.DTOs.Kanban;

/// <summary>
/// Görevi bir sütuna ve konuma taşır. <see cref="TargetPosition"/> sıfır tabanlıdır ve taşınan görev
/// mevcut yerinden çıkarıldıktan sonra hedef sütundaki ekleme indeksini ifade eder:
/// 0 = en başa, hedef sütundaki (taşınan görev hariç) görev sayısı = en sona.
/// </summary>
public sealed record MoveWorkItemRequest
{
    public required WorkItemStatus TargetStatus { get; init; }
    public required int TargetPosition { get; init; }
}
