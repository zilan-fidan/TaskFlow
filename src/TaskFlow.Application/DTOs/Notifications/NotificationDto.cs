using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.DTOs.Notifications;

public sealed record NotificationDto(
    Guid Id,
    Guid? WorkItemId,
    string Title,
    string Message,
    NotificationType Type,
    DateTime CreatedAtUtc,
    DateTime? ReadAtUtc,
    bool IsRead,
    DateTime? ReminderDueAtUtc);
