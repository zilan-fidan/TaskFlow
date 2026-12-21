using TaskFlow.Domain.Entities;

namespace TaskFlow.Application.Interfaces.Persistence;

/// <summary>
/// Kullanıcı hesaplarına erişim sözleşmesi.
/// Döndürülen entity'ler izlenir (tracked); üzerlerindeki değişiklikler
/// <see cref="IUnitOfWork.SaveChangesAsync"/> çağrısıyla kaydedilir.
/// Repository kendi başına değişiklik kaydetmez.
/// </summary>
public interface IUserAccountRepository
{
    Task<UserAccount?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// <paramref name="normalizedEmail"/> Domain ile aynı biçimde (Trim + ToLowerInvariant)
    /// normalize edilmiş olmalıdır; repository ek dönüşüm yapmaz.
    /// </summary>
    Task<UserAccount?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);

    /// <summary>Kaydı ekleme için işaretler; kalıcı hale gelmesi için IUnitOfWork gerekir.</summary>
    Task AddAsync(UserAccount userAccount, CancellationToken cancellationToken = default);
}
