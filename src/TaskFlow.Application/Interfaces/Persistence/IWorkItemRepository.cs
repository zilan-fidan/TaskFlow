using TaskFlow.Domain.Entities;

namespace TaskFlow.Application.Interfaces.Persistence;

/// <summary>
/// Görev erişim sözleşmesi. Görevin sahibi, bağlı olduğu projenin <c>OwnerId</c> değeridir;
/// tüm sorgular bu sahiplik kontrolünü içerir. Başka kullanıcıya ait görevler null veya boş liste olarak döner.
/// Döndürülen entity'ler izlenir; değişiklikler <see cref="IUnitOfWork.SaveChangesAsync"/> ile kaydedilir.
/// </summary>
public interface IWorkItemRepository
{
    Task<WorkItem?> GetByIdAsync(Guid ownerId, Guid workItemId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Projenin görevlerini Kanban düzenine göre (Status, ardından Position) sıralı döndürür.
    /// Proje kullanıcıya ait değilse boş liste döner.
    /// </summary>
    Task<IReadOnlyList<WorkItem>> ListByProjectAsync(Guid ownerId, Guid projectId, CancellationToken cancellationToken = default);

    /// <summary>Kullanıcının tüm projelerindeki görevleri döndürür.</summary>
    Task<IReadOnlyList<WorkItem>> ListByOwnerAsync(Guid ownerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Bitiş tarihi [<paramref name="startUtc"/>, <paramref name="endExclusiveUtc"/>) aralığında olan,
    /// kullanıcıya ait görevleri proje adıyla birlikte tek sorguda döndürür. Bitiş tarihi olmayan görevler
    /// dahil edilmez; tüm durumlar dahildir. Sıralama: DueAtUtc, ardından Id.
    /// <paramref name="projectId"/> verilirse yalnızca o projenin görevleri döner (sahiplik yine uygulanır).
    /// Salt okunurdur: sonuçlar izlenmez. Tarihler UTC olmalıdır.
    /// </summary>
    Task<IReadOnlyList<DueWorkItemReadModel>> ListDueBetweenAsync(
        Guid ownerId,
        DateTime startUtc,
        DateTime endExclusiveUtc,
        Guid? projectId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Kullanıcının Done olmayan ve teslim tarihi <paramref name="dueOnOrBeforeUtc"/> veya öncesinde olan
    /// görevlerini proje adıyla birlikte tek sorguda döndürür. Sıralama: DueAtUtc, ardından Id.
    /// Salt okunurdur: sonuçlar izlenmez. Tarih UTC olmalıdır.
    /// </summary>
    Task<IReadOnlyList<DueWorkItemReadModel>> ListOpenDueOnOrBeforeAsync(
        Guid ownerId,
        DateTime dueOnOrBeforeUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Kaydı ekleme için işaretler; kalıcı hale gelmesi için IUnitOfWork gerekir.
    /// Çağıran taraf, görevin projesinin kullanıcıya ait olduğunu önceden doğrulamalıdır.
    /// </summary>
    Task AddAsync(WorkItem workItem, CancellationToken cancellationToken = default);

    /// <summary>
    /// Silme için işaretler. Görev, sahiplik kontrollü <see cref="GetByIdAsync"/> ile alınmış olmalıdır.
    /// Bağlı bildirimlerin WorkItemId alanı veritabanında null yapılır.
    /// </summary>
    void Remove(WorkItem workItem);
}
