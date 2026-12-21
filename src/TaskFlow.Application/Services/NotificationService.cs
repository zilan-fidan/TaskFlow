using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Notifications;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Application.Mappings;

namespace TaskFlow.Application.Services;

public sealed class NotificationService : INotificationService
{
    private const string NotificationNotFoundMessage = "Bildirim bulunamadı.";
    private const string InvalidUserMessage = "Kullanıcı kimliği geçersiz.";
    private const string InvalidNotificationIdMessage = "Bildirim kimliği geçersiz.";

    private readonly INotificationRepository _notifications;
    private readonly IUnitOfWork _unitOfWork;

    public NotificationService(INotificationRepository notifications, IUnitOfWork unitOfWork)
    {
        _notifications = notifications;
        _unitOfWork = unitOfWork;
    }

    public async Task<ServiceResult<IReadOnlyList<NotificationDto>>> GetNotificationsAsync(
        Guid userId,
        bool unreadOnly = false,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return ServiceResult<IReadOnlyList<NotificationDto>>.InvalidInput(InvalidUserMessage);
        }

        var notifications = unreadOnly
            ? await _notifications.ListUnreadByUserAsync(userId, cancellationToken)
            : await _notifications.ListByUserAsync(userId, cancellationToken);

        IReadOnlyList<NotificationDto> dtos = notifications.Select(notification => notification.ToDto()).ToList();
        return ServiceResult<IReadOnlyList<NotificationDto>>.Success(dtos);
    }

    public async Task<ServiceResult<int>> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return ServiceResult<int>.InvalidInput(InvalidUserMessage);
        }

        var count = await _notifications.CountUnreadAsync(userId, cancellationToken);
        return ServiceResult<int>.Success(count);
    }

    public Task<ServiceResult<NotificationDto>> MarkAsReadAsync(
        Guid userId,
        Guid notificationId,
        CancellationToken cancellationToken = default) =>
        ChangeReadStateAsync(userId, notificationId, markAsRead: true, cancellationToken);

    public Task<ServiceResult<NotificationDto>> MarkAsUnreadAsync(
        Guid userId,
        Guid notificationId,
        CancellationToken cancellationToken = default) =>
        ChangeReadStateAsync(userId, notificationId, markAsRead: false, cancellationToken);

    public async Task<ServiceResult<int>> MarkAllAsReadAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return ServiceResult<int>.InvalidInput(InvalidUserMessage);
        }

        var unread = await _notifications.ListUnreadByUserAsync(userId, cancellationToken);
        if (unread.Count == 0)
        {
            return ServiceResult<int>.Success(0);
        }

        foreach (var notification in unread)
        {
            notification.MarkAsRead();
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return ServiceResult<int>.Success(unread.Count);
    }

    private async Task<ServiceResult<NotificationDto>> ChangeReadStateAsync(
        Guid userId,
        Guid notificationId,
        bool markAsRead,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            return ServiceResult<NotificationDto>.InvalidInput(InvalidUserMessage);
        }

        if (notificationId == Guid.Empty)
        {
            return ServiceResult<NotificationDto>.InvalidInput(InvalidNotificationIdMessage);
        }

        var notification = await _notifications.GetByIdAsync(userId, notificationId, cancellationToken);
        if (notification is null)
        {
            return ServiceResult<NotificationDto>.NotFound(NotificationNotFoundMessage);
        }

        if (notification.IsRead == markAsRead)
        {
            return ServiceResult<NotificationDto>.Success(notification.ToDto());
        }

        if (markAsRead)
        {
            notification.MarkAsRead();
        }
        else
        {
            notification.MarkAsUnread();
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return ServiceResult<NotificationDto>.Success(notification.ToDto());
    }
}
