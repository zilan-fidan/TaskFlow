using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Notifications;

namespace TaskFlow.Application.Interfaces.Services;

/// <summary>
/// Kullanıcının kendi bildirimlerini yönetir. Bulunamayan ve başka kullanıcıya ait bildirimler aynı
/// <see cref="ServiceResultStatus.NotFound"/> sonucunu verir. Beklenmeyen kalıcılık hataları istisna olarak iletilir.
/// </summary>
public interface INotificationService
{
    /// <summary>Bildirimleri en yeniden eskiye döndürür; <paramref name="unreadOnly"/> ile yalnızca okunmamışlar.</summary>
    Task<ServiceResult<IReadOnlyList<NotificationDto>>> GetNotificationsAsync(
        Guid userId,
        bool unreadOnly = false,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<int>> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Zaten okunmuşsa ilk okunma zamanı korunur ve kaydetme yapılmaz.</summary>
    Task<ServiceResult<NotificationDto>> MarkAsReadAsync(
        Guid userId,
        Guid notificationId,
        CancellationToken cancellationToken = default);

    /// <summary>Zaten okunmamışsa kaydetme yapılmaz.</summary>
    Task<ServiceResult<NotificationDto>> MarkAsUnreadAsync(
        Guid userId,
        Guid notificationId,
        CancellationToken cancellationToken = default);

    /// <summary>Tüm okunmamış bildirimleri tek kaydetmeyle okundu yapar; işaretlenen bildirim sayısını döndürür.</summary>
    Task<ServiceResult<int>> MarkAllAsReadAsync(Guid userId, CancellationToken cancellationToken = default);
}
