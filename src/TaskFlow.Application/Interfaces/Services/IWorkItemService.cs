using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.WorkItems;

namespace TaskFlow.Application.Interfaces.Services;

/// <summary>
/// Görev yönetimi. Tüm işlemler çağıran kullanıcının <c>ownerId</c> değeriyle sınırlıdır; görevin sahibi
/// bağlı olduğu projenin sahibidir. Bulunamayan ve başka kullanıcıya ait projeler/görevler aynı
/// <see cref="ServiceResultStatus.NotFound"/> sonucunu verir. Beklenmeyen kalıcılık hataları istisna olarak iletilir.
/// </summary>
public interface IWorkItemService
{
    /// <summary>Görevi Todo durumunda ve Todo sütununun sonunda oluşturur.</summary>
    Task<ServiceResult<WorkItemDto>> CreateWorkItemAsync(
        Guid ownerId,
        CreateWorkItemRequest request,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<WorkItemDto>> GetWorkItemAsync(
        Guid ownerId,
        Guid workItemId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Projenin görevlerini Kanban düzeninde (Status, Position) döndürür.
    /// Proje yoksa veya kullanıcıya ait değilse NotFound döner.
    /// </summary>
    Task<ServiceResult<IReadOnlyList<WorkItemDto>>> GetProjectWorkItemsAsync(
        Guid ownerId,
        Guid projectId,
        CancellationToken cancellationToken = default);

    /// <summary>Kullanıcının tüm projelerindeki görevleri döndürür.</summary>
    Task<ServiceResult<IReadOnlyList<WorkItemDto>>> GetAllWorkItemsAsync(
        Guid ownerId,
        CancellationToken cancellationToken = default);

    /// <summary>Tüm girdiler doğrulanmadan hiçbir alan değiştirilmez.</summary>
    Task<ServiceResult<WorkItemDto>> UpdateWorkItemAsync(
        Guid ownerId,
        Guid workItemId,
        UpdateWorkItemRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Görevi siler; bağlı bildirimlerin görev bağlantısı kaldırılır.</summary>
    Task<ServiceResult> DeleteWorkItemAsync(
        Guid ownerId,
        Guid workItemId,
        CancellationToken cancellationToken = default);
}
