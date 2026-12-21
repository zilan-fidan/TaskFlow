using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Domain.Entities;

namespace TaskFlow.Infrastructure.Persistence.Repositories;

public sealed class NotificationRepository : INotificationRepository
{
    private readonly TaskFlowDbContext _context;

    public NotificationRepository(TaskFlowDbContext context)
    {
        _context = context;
    }

    public Task<Notification?> GetByIdAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken = default) =>
        _context.Notifications
            .SingleOrDefaultAsync(
                notification => notification.Id == notificationId && notification.UserId == userId,
                cancellationToken);

    public async Task<IReadOnlyList<Notification>> ListByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await _context.Notifications
            .Where(notification => notification.UserId == userId)
            .OrderByDescending(notification => notification.CreatedAtUtc)
            .ThenByDescending(notification => notification.Id)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(Notification notification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        await _context.Notifications.AddAsync(notification, cancellationToken);
    }

    public void Remove(Notification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        _context.Notifications.Remove(notification);
    }
}
