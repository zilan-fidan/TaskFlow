using TaskFlow.Domain.Entities;

namespace TaskFlow.Application.Interfaces.Persistence;

/// <summary>
/// Proje erişim sözleşmesi. Tüm sorgular sahiplik kontrolü içerir:
/// yalnızca <c>OwnerId</c> değeri verilen kullanıcıya ait projeler döner.
/// Başka kullanıcıya ait bir proje, var olmasa bile yokmuş gibi (null) davranılır.
/// Döndürülen entity'ler izlenir; değişiklikler <see cref="IUnitOfWork.SaveChangesAsync"/> ile kaydedilir.
/// </summary>
public interface IProjectRepository
{
    Task<Project?> GetByIdAsync(Guid ownerId, Guid projectId, CancellationToken cancellationToken = default);

    /// <summary>Kullanıcının projelerini oluşturulma tarihine göre sıralı döndürür.</summary>
    Task<IReadOnlyList<Project>> ListByOwnerAsync(Guid ownerId, CancellationToken cancellationToken = default);

    /// <summary>Kaydı ekleme için işaretler; kalıcı hale gelmesi için IUnitOfWork gerekir.</summary>
    Task AddAsync(Project project, CancellationToken cancellationToken = default);

    /// <summary>
    /// Silme için işaretler. Proje, sahiplik kontrollü <see cref="GetByIdAsync"/> ile alınmış olmalıdır.
    /// Bağlı görevler veritabanında zincirleme silinir.
    /// </summary>
    void Remove(Project project);
}
