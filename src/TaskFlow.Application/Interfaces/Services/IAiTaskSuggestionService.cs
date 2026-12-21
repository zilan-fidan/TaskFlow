using TaskFlow.Application.DTOs.AI;

namespace TaskFlow.Application.Interfaces.Services;

/// <summary>
/// Kullanıcıya ait bir proje için yapay zekâ ile Türkçe görev önerileri üretir.
/// Öneriler doğrulanır ama veritabanına kaydedilmez.
/// </summary>
public interface IAiTaskSuggestionService
{
    Task<TaskSuggestionResult> GenerateSuggestionsAsync(
        Guid ownerId,
        GenerateTaskSuggestionsRequest request,
        CancellationToken cancellationToken = default);
}
