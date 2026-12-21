namespace TaskFlow.Application.Interfaces.Persistence;

/// <summary>
/// Repository'ler üzerinden yapılan ekleme, güncelleme ve silme işlemlerini
/// tek bir işlem olarak kalıcı hale getirir. Değişiklikleri kaydetmenin tek yolu budur.
/// </summary>
public interface IUnitOfWork
{
    /// <returns>Etkilenen kayıt sayısı.</returns>
    /// <exception cref="Exceptions.DuplicateEmailException">
    /// Kaydedilen kullanıcının e-postası başka bir hesapta zaten varsa. Bu durumda hiçbir değişiklik
    /// kaydedilmez, ancak bekleyen değişiklikler kapsamda kalır; kapsam yeniden kullanılmamalıdır.
    /// </exception>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
