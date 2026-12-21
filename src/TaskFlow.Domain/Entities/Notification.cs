using TaskFlow.Domain.Enums;

namespace TaskFlow.Domain.Entities;

public class Notification
{
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid? WorkItemId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Message { get; private set; } = string.Empty;
    public NotificationType Type { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? ReadAtUtc { get; private set; }

    /// <summary>
    /// Otomatik teslim tarihi bildirimlerinde, bildirimin üretildiği görev teslim tarihi (UTC).
    /// Aynı görev, tarih ve tür için tekrarlanan bildirimleri ayırt etmekte kullanılır.
    /// Diğer bildirimlerde null'dır.
    /// </summary>
    public DateTime? ReminderDueAtUtc { get; private set; }

    public bool IsRead => ReadAtUtc.HasValue;

    // EF Core materialization.
    private Notification()
    {
    }

    public Notification(
        Guid userId,
        string title,
        string message,
        NotificationType type,
        Guid? workItemId = null,
        DateTime? reminderDueAtUtc = null)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("Kullanıcı kimliği boş olamaz.", nameof(userId));
        }

        if (workItemId == Guid.Empty)
        {
            throw new ArgumentException("Görev kimliği boş Guid olamaz; görev yoksa null verilmelidir.", nameof(workItemId));
        }

        if (reminderDueAtUtc is { } reminderDue)
        {
            if (workItemId is null)
            {
                throw new ArgumentException(
                    "Hatırlatma tarihi olan bildirim bir göreve bağlı olmalıdır.",
                    nameof(workItemId));
            }

            if (reminderDue.Kind != DateTimeKind.Utc)
            {
                throw new ArgumentException("Hatırlatma tarihi UTC olmalıdır.", nameof(reminderDueAtUtc));
            }
        }

        Id = Guid.CreateVersion7();
        UserId = userId;
        WorkItemId = workItemId;
        ReminderDueAtUtc = reminderDueAtUtc;
        Title = NormalizeRequiredText(title, "Bildirim başlığı boş olamaz.", nameof(title));
        Message = NormalizeRequiredText(message, "Bildirim mesajı boş olamaz.", nameof(message));
        Type = EnsureDefined(type, nameof(type));
        CreatedAtUtc = DateTime.UtcNow;
    }

    /// <summary>
    /// Otomatik teslim tarihi bildirimi oluşturur. Tür yalnızca <see cref="NotificationType.DueSoon"/> veya
    /// <see cref="NotificationType.Overdue"/> olabilir; görev kimliği ve UTC teslim tarihi zorunludur.
    /// </summary>
    public static Notification CreateDeadlineReminder(
        Guid userId,
        Guid workItemId,
        NotificationType type,
        DateTime dueAtUtc,
        string title,
        string message)
    {
        if (type is not (NotificationType.DueSoon or NotificationType.Overdue))
        {
            throw new ArgumentOutOfRangeException(
                nameof(type),
                type,
                "Teslim tarihi bildirimi yalnızca DueSoon veya Overdue türünde olabilir.");
        }

        if (workItemId == Guid.Empty)
        {
            throw new ArgumentException("Görev kimliği boş olamaz.", nameof(workItemId));
        }

        if (dueAtUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Teslim tarihi UTC olmalıdır.", nameof(dueAtUtc));
        }

        return new Notification(userId, title, message, type, workItemId, dueAtUtc);
    }

    public void MarkAsRead()
    {
        if (IsRead)
        {
            return;
        }

        ReadAtUtc = DateTime.UtcNow;
    }

    public void MarkAsUnread() => ReadAtUtc = null;

    private static string NormalizeRequiredText(string value, string errorMessage, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException(errorMessage, paramName);
        }

        return value.Trim();
    }

    private static TEnum EnsureDefined<TEnum>(TEnum value, string paramName)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException(paramName, value, $"Geçersiz {typeof(TEnum).Name} değeri.");
        }

        return value;
    }
}
