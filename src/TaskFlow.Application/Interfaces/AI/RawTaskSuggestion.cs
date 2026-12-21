namespace TaskFlow.Application.Interfaces.AI;

/// <summary>
/// Sağlayıcıdan gelen, henüz doğrulanmamış öneri. Değerler güvenilir kabul edilmez; eksik veya yanlış türdeki
/// alanlar null gelir ve <c>AiTaskSuggestionService</c> tarafından Domain kurallarına göre doğrulanır.
/// </summary>
public sealed record RawTaskSuggestion(string? Title, string? Description, string? Priority);
