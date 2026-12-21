using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Kanban;

namespace TaskFlow.Application.Interfaces.Services;

/// <summary>
/// Kanban panosu işlemleri. Bulunamayan ve başka kullanıcıya ait projeler/görevler aynı
/// <see cref="ServiceResultStatus.NotFound"/> sonucunu verir. Beklenmeyen kalıcılık hataları istisna olarak iletilir.
/// </summary>
public interface IKanbanService
{
    Task<ServiceResult<KanbanBoardDto>> GetBoardAsync(
        Guid ownerId,
        Guid projectId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Görevi taşır, etkilenen sütunların Position değerlerini 0'dan kesintisiz yeniden düzenler
    /// ve güncel panoyu döndürür. Değişiklik yoksa kaydetme yapılmaz.
    /// Görevin durumu değişirse aynı kaydetme işleminde görev sahibine bir StatusChanged bildirimi eklenir;
    /// aynı sütunda yeniden sıralama bildirim üretmez.
    /// </summary>
    Task<ServiceResult<KanbanBoardDto>> MoveWorkItemAsync(
        Guid ownerId,
        Guid workItemId,
        MoveWorkItemRequest request,
        CancellationToken cancellationToken = default);
}
