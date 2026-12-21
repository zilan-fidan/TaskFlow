namespace TaskFlow.Application.Interfaces.Persistence;

/// <summary>
/// Repository'ler üzerinden yapılan ekleme, güncelleme ve silme işlemlerini
/// tek bir işlem olarak kalıcı hale getirir. Değişiklikleri kaydetmenin tek yolu budur.
/// </summary>
public interface IUnitOfWork
{
    /// <returns>Etkilenen kayıt sayısı.</returns>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
