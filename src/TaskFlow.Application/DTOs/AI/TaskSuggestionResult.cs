namespace TaskFlow.Application.DTOs.AI;

/// <summary>
/// Görev önerisi sonucu. Başarılı sonuçta <see cref="Suggestions"/> en az bir öneri içerir; diğer durumlarda
/// <see cref="ErrorMessage"/> kullanıcıya gösterilebilecek genel bir mesajdır ve API anahtarı, istek içeriği
/// veya ham sağlayıcı yanıtı içermez.
/// </summary>
public sealed class TaskSuggestionResult
{
    private TaskSuggestionResult(
        TaskSuggestionStatus status,
        IReadOnlyList<TaskSuggestionDto> suggestions,
        string? errorMessage)
    {
        Status = status;
        Suggestions = suggestions;
        ErrorMessage = errorMessage;
    }

    public TaskSuggestionStatus Status { get; }
    public IReadOnlyList<TaskSuggestionDto> Suggestions { get; }
    public string? ErrorMessage { get; }
    public bool IsSuccess => Status == TaskSuggestionStatus.Success;

    public static TaskSuggestionResult Success(IReadOnlyList<TaskSuggestionDto> suggestions)
    {
        ArgumentNullException.ThrowIfNull(suggestions);
        if (suggestions.Count == 0)
        {
            throw new ArgumentException("Başarılı sonuç en az bir öneri içermelidir.", nameof(suggestions));
        }

        return new TaskSuggestionResult(TaskSuggestionStatus.Success, suggestions, null);
    }

    public static TaskSuggestionResult Failure(TaskSuggestionStatus status, string errorMessage)
    {
        if (status == TaskSuggestionStatus.Success || !Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Hata sonucu için geçersiz durum.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);
        return new TaskSuggestionResult(status, [], errorMessage);
    }
}
