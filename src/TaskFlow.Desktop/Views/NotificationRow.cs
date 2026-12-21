using TaskFlow.Application.DTOs.Notifications;
using TaskFlow.Desktop.Ui;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Desktop.Views;

/// <summary>
/// Bildirim tablosunun satırı. Kimlikler tabloda gösterilmez. Bağlı görev silinmişse <see cref="HasWorkItem"/>
/// false olur; bildirim yine de güvenle listelenir (görev bağlantısı kullanılmaz).
/// </summary>
public sealed class NotificationRow
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public required string Message { get; init; }
    public required NotificationType Type { get; init; }
    public required string TypeText { get; init; }
    public required DateTime CreatedAtUtc { get; init; }
    public required string CreatedAt { get; init; }

    /// <summary>
    /// Hatırlatmanın teslim zamanı, kullanıcının yerel saatiyle. Durum değişikliği bildirimlerinde ve teslim zamanı
    /// kaydı olmayan bildirimlerde boştur.
    /// </summary>
    public required string DueAt { get; init; }
    public required bool IsRead { get; init; }
    public required string ReadText { get; init; }
    public required bool HasWorkItem { get; init; }

    public static NotificationRow From(NotificationDto notification) => new()
    {
        Id = notification.Id,
        Title = notification.Title,
        Message = string.Join(' ', notification.Message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)),
        Type = notification.Type,
        TypeText = NotificationBadges.Name(notification.Type),
        CreatedAtUtc = notification.CreatedAtUtc,
        CreatedAt = UiFormats.LocalDateTime(notification.CreatedAtUtc),
        DueAt = notification.Type != NotificationType.StatusChanged && notification.ReminderDueAtUtc is { } dueAtUtc
            ? UiFormats.LocalDateTime(dueAtUtc)
            : string.Empty,
        IsRead = notification.IsRead,
        ReadText = notification.IsRead ? "Okundu" : "Okunmadı",
        HasWorkItem = notification.WorkItemId is not null
    };
}
