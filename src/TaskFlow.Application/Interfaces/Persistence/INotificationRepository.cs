using TaskFlow.Domain.Entities;

namespace TaskFlow.Application.Interfaces.Persistence;

/// <summary>
/// Bildirim erişim sözleşmesi. Tüm sorgular <c>UserId</c> ile sahiplik kontrolü içerir;
/// başka kullanıcıya ait bildirimler null veya boş liste olarak döner.
/// Döndürülen entity'ler izlenir; değişiklikler <see cref="IUnitOfWork.SaveChangesAsync"/> ile kaydedilir.
/// </summary>
public interface INotificationRepository
{
    Task<Notification?> GetByIdAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken = default);

    /// <summary>Kullanıcının bildirimlerini en yeniden eskiye sıralı döndürür.</summary>
    Task<IReadOnlyList<Notification>> ListByUserAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Kullanıcının okunmamış bildirimlerini en yeniden eskiye sıralı döndürür (CreatedAtUtc, ardından Id).
    /// Döndürülen entity'ler izlenir; toplu okundu işaretleme için kullanılabilir.
    /// </summary>
    Task<IReadOnlyList<Notification>> ListUnreadByUserAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Kullanıcının okunmamış bildirim sayısını veritabanında hesaplar.</summary>
    Task<int> CountUnreadAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Kullanıcının verilen görevler için daha önce üretilmiş otomatik teslim tarihi bildirimlerinin
    /// anahtarlarını tek sorguda döndürür (ReminderDueAtUtc dolu olanlar). Salt okunurdur.
    /// </summary>
    Task<IReadOnlyList<DeadlineReminderKey>> ListDeadlineReminderKeysAsync(
        Guid userId,
        IReadOnlyCollection<Guid> workItemIds,
        CancellationToken cancellationToken = default);

    /// <summary>Kaydı ekleme için işaretler; kalıcı hale gelmesi için IUnitOfWork gerekir.</summary>
    Task AddAsync(Notification notification, CancellationToken cancellationToken = default);

    /// <summary>
    /// Silme için işaretler. Bildirim, sahiplik kontrollü <see cref="GetByIdAsync"/> ile alınmış olmalıdır.
    /// </summary>
    void Remove(Notification notification);
}
