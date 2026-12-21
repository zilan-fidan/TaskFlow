using TaskFlow.Application.Common;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.Services;

public sealed class DeadlineReminderService : IDeadlineReminderService
{
    public static readonly TimeSpan DueSoonWindow = TimeSpan.FromHours(24);

    private readonly IWorkItemRepository _workItems;
    private readonly INotificationRepository _notifications;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public DeadlineReminderService(
        IWorkItemRepository workItems,
        INotificationRepository notifications,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider)
    {
        _workItems = workItems;
        _notifications = notifications;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public async Task<ServiceResult<int>> GenerateAsync(Guid ownerId, CancellationToken cancellationToken = default)
    {
        if (ownerId == Guid.Empty)
        {
            return ServiceResult<int>.InvalidInput("Kullanıcı kimliği geçersiz.");
        }

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        // Sorgu 1: kullanıcının açık ve teslim tarihi pencere sonuna kadar olan görevleri.
        var candidates = await _workItems.ListOpenDueOnOrBeforeAsync(
            ownerId,
            nowUtc + DueSoonWindow,
            cancellationToken);

        if (candidates.Count == 0)
        {
            return ServiceResult<int>.Success(0);
        }

        // Sorgu 2: bu görevler için daha önce üretilmiş hatırlatmalar.
        var workItemIds = candidates.Select(candidate => candidate.WorkItemId).ToList();
        var existingKeys = (await _notifications.ListDeadlineReminderKeysAsync(ownerId, workItemIds, cancellationToken))
            .ToHashSet();

        var created = 0;
        foreach (var candidate in candidates)
        {
            var type = candidate.DueAtUtc <= nowUtc ? NotificationType.Overdue : NotificationType.DueSoon;
            var key = new DeadlineReminderKey(candidate.WorkItemId, type, candidate.DueAtUtc);
            if (existingKeys.Contains(key))
            {
                continue;
            }

            var (title, message) = BuildText(type, candidate);
            var notification = Notification.CreateDeadlineReminder(
                ownerId,
                candidate.WorkItemId,
                type,
                candidate.DueAtUtc,
                title,
                message);

            await _notifications.AddAsync(notification, cancellationToken);
            created++;
        }

        if (created > 0)
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return ServiceResult<int>.Success(created);
    }

    /// <summary>
    /// Mesaj saat içermez: teslim zamanı <see cref="Notification.ReminderDueAtUtc"/> alanında UTC olarak saklanır ve
    /// arayüzde kullanıcının yerel saatiyle ayrı gösterilir.
    /// </summary>
    private static (string Title, string Message) BuildText(NotificationType type, DueWorkItemReadModel workItem) =>
        type == NotificationType.Overdue
            ? ("Görevin teslim tarihi geçti",
                $"\"{workItem.Title}\" görevinin ({workItem.ProjectName}) teslim tarihi geçti.")
            : ("Görevin teslim tarihi yaklaşıyor",
                $"\"{workItem.Title}\" görevinin ({workItem.ProjectName}) teslim tarihi yaklaşıyor.");
}
