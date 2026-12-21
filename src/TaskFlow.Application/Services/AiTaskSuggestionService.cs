using TaskFlow.Application.DTOs.AI;
using TaskFlow.Application.Interfaces.AI;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.Services;

/// <summary>
/// Yapay zekâ görev önerisi servisi. Salt okunurdur: IUnitOfWork bağımlılığı yoktur, öneriler kaydedilmez.
/// Sağlayıcı yanıtı güvenilir kabul edilmez; her öneri WorkItem kurallarına göre doğrulanır, geçersizler atılır.
/// </summary>
public sealed class AiTaskSuggestionService : IAiTaskSuggestionService
{
    private readonly IProjectRepository _projects;
    private readonly ITaskSuggestionProvider _provider;

    public AiTaskSuggestionService(IProjectRepository projects, ITaskSuggestionProvider provider)
    {
        _projects = projects;
        _provider = provider;
    }

    public async Task<TaskSuggestionResult> GenerateSuggestionsAsync(
        Guid ownerId,
        GenerateTaskSuggestionsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var inputError = ValidateRequest(ownerId, request);
        if (inputError is not null)
        {
            return TaskSuggestionResult.Failure(TaskSuggestionStatus.InvalidInput, inputError);
        }

        // Sahiplik kontrollü sorgu: başka kullanıcının projesi ile olmayan proje aynı sonucu verir.
        var project = await _projects.GetByIdAsync(ownerId, request.ProjectId, cancellationToken);
        if (project is null)
        {
            return TaskSuggestionResult.Failure(TaskSuggestionStatus.NotFound, "Proje bulunamadı.");
        }

        // Sağlayıcıya yalnızca bu dört değer gider; kimlikler ve kullanıcı bilgileri gönderilmez.
        var prompt = new TaskSuggestionPrompt(project.Name, project.Description, request.Goal.Trim(), request.Count);
        var providerResult = await _provider.GenerateAsync(prompt, cancellationToken);
        if (!providerResult.IsSuccess)
        {
            return TaskSuggestionResult.Failure(providerResult.Status, MessageFor(providerResult.Status));
        }

        var suggestions = ValidateSuggestions(providerResult.Suggestions, request.Count);
        if (suggestions.Count == 0)
        {
            return TaskSuggestionResult.Failure(
                TaskSuggestionStatus.InvalidResponse,
                MessageFor(TaskSuggestionStatus.InvalidResponse));
        }

        return TaskSuggestionResult.Success(suggestions);
    }

    private static string? ValidateRequest(Guid ownerId, GenerateTaskSuggestionsRequest request)
    {
        if (ownerId == Guid.Empty)
        {
            return "Kullanıcı kimliği geçersiz.";
        }

        if (request.ProjectId == Guid.Empty)
        {
            return "Proje kimliği geçersiz.";
        }

        if (string.IsNullOrWhiteSpace(request.Goal))
        {
            return "Öneri isteği boş olamaz.";
        }

        if (request.Goal.Trim().Length > GenerateTaskSuggestionsRequest.MaxGoalLength)
        {
            return $"Öneri isteği en fazla {GenerateTaskSuggestionsRequest.MaxGoalLength} karakter olabilir.";
        }

        if (request.Count is < GenerateTaskSuggestionsRequest.MinCount or > GenerateTaskSuggestionsRequest.MaxCount)
        {
            return $"Öneri sayısı {GenerateTaskSuggestionsRequest.MinCount} ile {GenerateTaskSuggestionsRequest.MaxCount} arasında olmalıdır.";
        }

        return null;
    }

    /// <summary>
    /// Geçerli önerileri sırayla alır: WorkItem başlık/açıklama kuralları (kırpma sonrası uzunluk), kontrol
    /// karakteri içermeyen başlık, adıyla verilmiş geçerli öncelik ve aynı başlığın tekrar etmemesi.
    /// En fazla <paramref name="count"/> öneri döner.
    /// </summary>
    private static List<TaskSuggestionDto> ValidateSuggestions(IReadOnlyList<RawTaskSuggestion> rawSuggestions, int count)
    {
        var result = new List<TaskSuggestionDto>(count);
        var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in rawSuggestions)
        {
            if (result.Count == count)
            {
                break;
            }

            if (raw is null || !TryNormalizeTitle(raw.Title, out var title)
                || !TryNormalizeDescription(raw.Description, out var description)
                || !TryParsePriority(raw.Priority, out var priority)
                || !seenTitles.Add(title))
            {
                continue;
            }

            result.Add(new TaskSuggestionDto(title, description, priority));
        }

        return result;
    }

    private static bool TryNormalizeTitle(string? value, out string title)
    {
        title = value?.Trim() ?? string.Empty;
        return title.Length is > 0 and <= WorkItem.MaxTitleLength && !title.Any(char.IsControl);
    }

    private static bool TryNormalizeDescription(string? value, out string? description)
    {
        description = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return description is null || description.Length <= WorkItem.MaxDescriptionLength;
    }

    /// <summary>Yalnızca "Low", "Medium", "High" adları (büyük/küçük harf duyarsız) kabul edilir; sayılar reddedilir.</summary>
    private static bool TryParsePriority(string? value, out WorkItemPriority priority)
    {
        foreach (var candidate in Enum.GetValues<WorkItemPriority>())
        {
            if (string.Equals(value?.Trim(), candidate.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                priority = candidate;
                return true;
            }
        }

        priority = default;
        return false;
    }

    private static string MessageFor(TaskSuggestionStatus status) => status switch
    {
        TaskSuggestionStatus.NotConfigured =>
            "Yapay zekâ önerileri yapılandırılmamış. GEMINI_API_KEY ortam değişkenini tanımlayın.",
        TaskSuggestionStatus.AuthenticationFailed =>
            "Yapay zekâ servisi API anahtarını kabul etmedi. GEMINI_API_KEY değerini kontrol edin.",
        TaskSuggestionStatus.QuotaExceeded =>
            "Yapay zekâ servisinin kota veya istek sınırı aşıldı. Lütfen daha sonra tekrar deneyin.",
        TaskSuggestionStatus.Timeout =>
            "Yapay zekâ servisi zamanında yanıt vermedi. Lütfen tekrar deneyin.",
        TaskSuggestionStatus.NetworkError =>
            "Yapay zekâ servisine bağlanılamadı. İnternet bağlantınızı kontrol edin.",
        TaskSuggestionStatus.ServiceUnavailable =>
            "Yapay zekâ servisi şu anda kullanılamıyor. Lütfen daha sonra tekrar deneyin.",
        TaskSuggestionStatus.RequestRejected =>
            "Yapay zekâ servisi isteği reddetti. TASKFLOW_GEMINI_MODEL değerini kontrol edin.",
        TaskSuggestionStatus.InvalidResponse =>
            "Yapay zekâ servisinden geçerli öneri alınamadı. Lütfen tekrar deneyin.",
        _ => "Yapay zekâ önerileri alınamadı."
    };
}
