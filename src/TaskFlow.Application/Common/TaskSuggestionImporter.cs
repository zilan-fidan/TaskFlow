using TaskFlow.Application.DTOs.AI;
using TaskFlow.Application.DTOs.WorkItems;

namespace TaskFlow.Application.Common;

/// <summary>Bir önerinin görev olarak kaydedilme sonucu.</summary>
/// <param name="Index">Önerinin verilen listedeki sırası.</param>
/// <param name="WorkItemId">Başarılıysa oluşturulan görevin kimliği; başarısızsa null.</param>
/// <param name="ErrorMessage">Başarısızsa kullanıcıya gösterilebilecek mesaj.</param>
public sealed record TaskSuggestionImportItem(int Index, Guid? WorkItemId, string? ErrorMessage)
{
    public bool IsCreated => WorkItemId is not null;
}

/// <summary>
/// Toplu ekleme özeti. <see cref="Items"/> denenen önerileri sırayla içerir; durdurulduysa sonraki öneriler hiç
/// denenmemiştir (<see cref="NotAttemptedCount"/>) ve kaydedilmemiştir.
/// </summary>
public sealed record TaskSuggestionImportSummary(IReadOnlyList<TaskSuggestionImportItem> Items, int NotAttemptedCount)
{
    public int CreatedCount => Items.Count(item => item.IsCreated);
    public int FailedCount => Items.Count(item => !item.IsCreated);
    public bool WasStopped => NotAttemptedCount > 0;
}

/// <summary>
/// Kullanıcının onayladığı yapay zekâ önerilerini sırayla görev olarak kaydeder. Platformdan bağımsızdır; her
/// kayıt çağıranın verdiği <c>createInNewScope</c> ile (masaüstünde ayrı bir DI scope'unda) yapılır.
/// <list type="bullet">
/// <item>Bir önerinin başarısız olması diğerlerini engellemez; her sonuç ayrı raporlanır.</item>
/// <item>Durdurma yalnızca iki kayıt arasında uygulanır. Yürüyen kayıt iptal edilmez; böylece "kaydedildi mi?"
/// sorusu belirsiz kalmaz ve kaydedilmiş bir öneri yanlışlıkla yeniden denenmez.</item>
/// <item>Teslim tarihi belirlenmez; durum ve sıra servis kuralına göre (Todo, sütun sonu) atanır.</item>
/// </list>
/// Geri çağırma, çağıranın senkronizasyon bağlamında çalışır (ConfigureAwait kullanılmaz).
/// </summary>
public static class TaskSuggestionImporter
{
    public const string UnexpectedErrorMessage = "Görev kaydedilemedi. Lütfen tekrar deneyin.";

    /// <summary>Öneriyi görev isteğine çevirir: başlık, açıklama ve öncelik aynen; teslim tarihi yok.</summary>
    public static CreateWorkItemRequest ToCreateRequest(Guid projectId, TaskSuggestionDto suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        return new CreateWorkItemRequest
        {
            ProjectId = projectId,
            Title = suggestion.Title,
            Description = suggestion.Description,
            Priority = suggestion.Priority,
            DueAtUtc = null
        };
    }

    public static async Task<TaskSuggestionImportSummary> ImportAsync(
        Guid projectId,
        IReadOnlyList<TaskSuggestionDto> suggestions,
        Func<CreateWorkItemRequest, Task<ServiceResult<WorkItemDto>>> createInNewScope,
        Action<TaskSuggestionImportItem>? onItemCompleted = null,
        CancellationToken stopToken = default)
    {
        ArgumentNullException.ThrowIfNull(suggestions);
        ArgumentNullException.ThrowIfNull(createInNewScope);

        var items = new List<TaskSuggestionImportItem>(suggestions.Count);
        for (var index = 0; index < suggestions.Count; index++)
        {
            if (stopToken.IsCancellationRequested)
            {
                return new TaskSuggestionImportSummary(items, suggestions.Count - index);
            }

            TaskSuggestionImportItem item;
            try
            {
                var result = await createInNewScope(ToCreateRequest(projectId, suggestions[index]));
                item = result is { IsSuccess: true, Value: { } created }
                    ? new TaskSuggestionImportItem(index, created.Id, null)
                    : new TaskSuggestionImportItem(index, null, result?.ErrorMessage ?? UnexpectedErrorMessage);
            }
            catch (Exception)
            {
                // Ayrıntı kullanıcıya gösterilmez; diğer öneriler denenmeye devam eder.
                item = new TaskSuggestionImportItem(index, null, UnexpectedErrorMessage);
            }

            items.Add(item);
            onItemCompleted?.Invoke(item);
        }

        return new TaskSuggestionImportSummary(items, 0);
    }
}
