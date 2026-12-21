namespace TaskFlow.Application.DTOs.AI;

/// <summary>Bir proje için yapay zekâ görev önerisi isteği.</summary>
/// <param name="ProjectId">Önerilerin üretileceği, çağıran kullanıcıya ait proje.</param>
/// <param name="Goal">Kullanıcının hedefi veya isteği (kırpıldıktan sonra en fazla 1000 karakter).</param>
/// <param name="Count">İstenen öneri sayısı; varsayılan 3, geçerli aralık 1–5.</param>
public sealed record GenerateTaskSuggestionsRequest(
    Guid ProjectId,
    string Goal,
    int Count = GenerateTaskSuggestionsRequest.DefaultCount)
{
    public const int DefaultCount = 3;
    public const int MinCount = 1;
    public const int MaxCount = 5;
    public const int MaxGoalLength = 1000;
}
