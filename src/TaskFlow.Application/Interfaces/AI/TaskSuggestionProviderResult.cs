using TaskFlow.Application.DTOs.AI;

namespace TaskFlow.Application.Interfaces.AI;

/// <summary>
/// Sağlayıcı sonucu. Hata ayrıntısı (ham yanıt, istisna mesajı) bilerek taşınmaz; yalnızca durum bildirilir.
/// </summary>
public sealed class TaskSuggestionProviderResult
{
    private TaskSuggestionProviderResult(TaskSuggestionStatus status, IReadOnlyList<RawTaskSuggestion> suggestions)
    {
        Status = status;
        Suggestions = suggestions;
    }

    public TaskSuggestionStatus Status { get; }
    public IReadOnlyList<RawTaskSuggestion> Suggestions { get; }
    public bool IsSuccess => Status == TaskSuggestionStatus.Success;

    public static TaskSuggestionProviderResult Success(IReadOnlyList<RawTaskSuggestion> suggestions)
    {
        ArgumentNullException.ThrowIfNull(suggestions);
        return new TaskSuggestionProviderResult(TaskSuggestionStatus.Success, suggestions);
    }

    public static TaskSuggestionProviderResult Failure(TaskSuggestionStatus status)
    {
        if (status is TaskSuggestionStatus.Success or TaskSuggestionStatus.InvalidInput or TaskSuggestionStatus.NotFound
            || !Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Sağlayıcı hatası için geçersiz durum.");
        }

        return new TaskSuggestionProviderResult(status, []);
    }
}
