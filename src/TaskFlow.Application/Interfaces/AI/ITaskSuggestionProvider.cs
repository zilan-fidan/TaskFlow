namespace TaskFlow.Application.Interfaces.AI;

/// <summary>
/// Yapay zekâ görev önerisi sağlayıcısı. Uygulamalar API anahtarını, istek içeriğini veya ham yanıtı loglamaz;
/// beklenen ağ, kota, zaman aşımı ve biçim hatalarını istisna yerine sonuç olarak döndürür.
/// Çağıranın iptali <see cref="OperationCanceledException"/> olarak iletilir.
/// </summary>
public interface ITaskSuggestionProvider
{
    Task<TaskSuggestionProviderResult> GenerateAsync(
        TaskSuggestionPrompt prompt,
        CancellationToken cancellationToken = default);
}
