using TaskFlow.Application.DTOs.Notifications;
using TaskFlow.Domain.Entities;

namespace TaskFlow.Application.Mappings;

internal static class NotificationMappings
{
    public static NotificationDto ToDto(this Notification notification) =>
        new(
            notification.Id,
            notification.WorkItemId,
            notification.Title,
            notification.Message,
            notification.Type,
            notification.CreatedAtUtc,
            notification.ReadAtUtc,
            notification.IsRead,
            notification.ReminderDueAtUtc);
}
