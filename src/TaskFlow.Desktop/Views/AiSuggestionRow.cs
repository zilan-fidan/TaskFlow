using TaskFlow.Application.DTOs.AI;
using TaskFlow.Desktop.Ui;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Desktop.Views;

public enum AiSuggestionState
{
    /// <summary>Henüz görev olarak eklenmedi.</summary>
    Pending,

    /// <summary>Görev olarak kaydedildi; bir daha eklenemez.</summary>
    Added,

    /// <summary>Kaydetme denendi ama başarısız oldu; tekrar seçilip eklenebilir.</summary>
    Failed
}

/// <summary>
/// AI Asistanı öneri tablosunun satırı. Yalnızca <see cref="Selected"/> düzenlenebilir; eklenen öneri kilitlenir
/// ve oluşturulan görevin kimliği saklanır, böylece aynı öneri ikinci kez kaydedilmez.
/// </summary>
public sealed class AiSuggestionRow
{
    private AiSuggestionRow(TaskSuggestionDto suggestion)
    {
        Suggestion = suggestion;
    }

    public TaskSuggestionDto Suggestion { get; }

    public bool Selected { get; set; } = true;

    public string Title => Suggestion.Title;
    public string Description => Suggestion.Description ?? "—";
    public WorkItemPriority Priority => Suggestion.Priority;
    public string PriorityText => DisplayNames.Priority(Suggestion.Priority);

    public AiSuggestionState State { get; private set; } = AiSuggestionState.Pending;
    public Guid? CreatedWorkItemId { get; private set; }
    public string? ErrorMessage { get; private set; }

    public bool CanSelect => State != AiSuggestionState.Added;

    public string StateText => State switch
    {
        AiSuggestionState.Added => "Eklendi",
        AiSuggestionState.Failed => $"Eklenemedi: {ErrorMessage}",
        _ => "Eklenmedi"
    };

    public static AiSuggestionRow From(TaskSuggestionDto suggestion) =>
        new(suggestion ?? throw new ArgumentNullException(nameof(suggestion)));

    public void MarkAdded(Guid workItemId)
    {
        State = AiSuggestionState.Added;
        CreatedWorkItemId = workItemId;
        ErrorMessage = null;
        Selected = false;
    }

    /// <summary>Başarısız öneri seçili kalır; kullanıcı yalnızca bunları tekrar deneyebilir.</summary>
    public void MarkFailed(string message)
    {
        State = AiSuggestionState.Failed;
        ErrorMessage = message;
        Selected = true;
    }
}
