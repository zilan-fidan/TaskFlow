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
        Guid? workItemId = null)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("Kullanıcı kimliği boş olamaz.", nameof(userId));
        }

        if (workItemId == Guid.Empty)
        {
            throw new ArgumentException("Görev kimliği boş Guid olamaz; görev yoksa null verilmelidir.", nameof(workItemId));
        }

        Id = Guid.CreateVersion7();
        UserId = userId;
        WorkItemId = workItemId;
        Title = NormalizeRequiredText(title, "Bildirim başlığı boş olamaz.", nameof(title));
        Message = NormalizeRequiredText(message, "Bildirim mesajı boş olamaz.", nameof(message));
        Type = EnsureDefined(type, nameof(type));
        CreatedAtUtc = DateTime.UtcNow;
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
