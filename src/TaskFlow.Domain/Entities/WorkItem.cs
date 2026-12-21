using TaskFlow.Domain.Enums;

namespace TaskFlow.Domain.Entities;

public class WorkItem
{
    /// <summary>Kırpılmış görev başlığının en fazla uzunluğu (UTF-16 karakter).</summary>
    public const int MaxTitleLength = 150;

    /// <summary>Kırpılmış görev açıklamasının en fazla uzunluğu (UTF-16 karakter).</summary>
    public const int MaxDescriptionLength = 4000;

    public Guid Id { get; private set; }
    public Guid ProjectId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public WorkItemStatus Status { get; private set; }
    public WorkItemPriority Priority { get; private set; }
    public DateTime? DueAtUtc { get; private set; }
    public int Position { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }

    // EF Core materialization.
    private WorkItem()
    {
    }

    public WorkItem(
        Guid projectId,
        string title,
        string? description = null,
        WorkItemPriority priority = WorkItemPriority.Medium,
        DateTime? dueAtUtc = null,
        int position = 0)
    {
        if (projectId == Guid.Empty)
        {
            throw new ArgumentException("Proje kimliği boş olamaz.", nameof(projectId));
        }

        Id = Guid.CreateVersion7();
        ProjectId = projectId;
        Title = NormalizeTitle(title);
        Description = NormalizeDescription(description);
        Status = WorkItemStatus.Todo;
        Priority = EnsureDefined(priority, nameof(priority));
        DueAtUtc = NormalizeUtc(dueAtUtc);
        Position = EnsureValidPosition(position);
        CreatedAtUtc = DateTime.UtcNow;
        UpdatedAtUtc = CreatedAtUtc;
    }

    public void UpdateDetails(string title, string? description, DateTime? dueAtUtc)
    {
        var normalizedTitle = NormalizeTitle(title);
        var normalizedDescription = NormalizeDescription(description);
        var normalizedDueAtUtc = NormalizeUtc(dueAtUtc);

        if (normalizedTitle == Title
            && normalizedDescription == Description
            && normalizedDueAtUtc == DueAtUtc)
        {
            return;
        }

        Title = normalizedTitle;
        Description = normalizedDescription;
        DueAtUtc = normalizedDueAtUtc;
        Touch();
    }

    public void ChangeDueDate(DateTime? dueAtUtc) => UpdateDetails(Title, Description, dueAtUtc);

    public void ChangeStatus(WorkItemStatus status)
    {
        EnsureDefined(status, nameof(status));

        if (status == Status)
        {
            return;
        }

        var now = DateTime.UtcNow;
        Status = status;
        CompletedAtUtc = status == WorkItemStatus.Done ? now : null;
        UpdatedAtUtc = now;
    }

    public void Start() => ChangeStatus(WorkItemStatus.InProgress);

    public void Complete() => ChangeStatus(WorkItemStatus.Done);

    public void Reopen() => ChangeStatus(WorkItemStatus.Todo);

    public void ChangePriority(WorkItemPriority priority)
    {
        EnsureDefined(priority, nameof(priority));

        if (priority == Priority)
        {
            return;
        }

        Priority = priority;
        Touch();
    }

    public void MoveTo(int position)
    {
        EnsureValidPosition(position);

        if (position == Position)
        {
            return;
        }

        Position = position;
        Touch();
    }

    private void Touch() => UpdatedAtUtc = DateTime.UtcNow;

    private static string NormalizeTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("Görev başlığı boş olamaz.", nameof(title));
        }

        var normalizedTitle = title.Trim();
        if (normalizedTitle.Length > MaxTitleLength)
        {
            throw new ArgumentException($"Görev başlığı en fazla {MaxTitleLength} karakter olabilir.", nameof(title));
        }

        return normalizedTitle;
    }

    private static string? NormalizeDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        var normalizedDescription = description.Trim();
        if (normalizedDescription.Length > MaxDescriptionLength)
        {
            throw new ArgumentException(
                $"Görev açıklaması en fazla {MaxDescriptionLength} karakter olabilir.",
                nameof(description));
        }

        return normalizedDescription;
    }

    private static int EnsureValidPosition(int position)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        return position;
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

    // Local tarihleri UTC'ye çevirir; Unspecified tarihleri reddeder.
    private static DateTime? NormalizeUtc(DateTime? value) => value?.Kind switch
    {
        null => null,
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.Value.ToUniversalTime(),
        _ => throw new ArgumentException(
            "Bitiş tarihinin türü (DateTimeKind) belirtilmelidir; Unspecified kabul edilmez.",
            "dueAtUtc")
    };
}
