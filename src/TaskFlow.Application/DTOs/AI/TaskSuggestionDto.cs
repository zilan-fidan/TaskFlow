using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.DTOs.AI;

/// <summary>
/// Doğrulanmış görev önerisi. Kaydedilmez; kullanıcı onaylarsa ayrıca görev olarak oluşturulabilir.
/// Alanlar WorkItem kurallarına uyar (başlık 1–150, açıklama en fazla 4000 karakter veya null).
/// </summary>
public sealed record TaskSuggestionDto(string Title, string? Description, WorkItemPriority Priority);
