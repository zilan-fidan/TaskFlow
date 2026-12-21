using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using TaskFlow.Application.Interfaces.Security;

namespace TaskFlow.Infrastructure.Security;

/// <summary>
/// ASP.NET Core Identity'nin <see cref="PasswordHasher{TUser}"/> sınıfını kullanır:
/// PBKDF2 (HMAC-SHA512), IdentityV3 biçimi, her özet için kütüphanenin ürettiği 128 bit rastgele salt.
/// Parolalar ve özetler hiçbir yerde loglanmaz.
/// </summary>
public sealed class IdentityPasswordHasherService : IPasswordHasherService
{
    public const int IterationCount = 220_000;

    // PasswordHasher kullanıcı nesnesini kullanmaz; yalnızca generic tip parametresi için gereklidir.
    private static readonly object UserPlaceholder = new();

    private readonly PasswordHasher<object> _passwordHasher = new(Options.Create(new PasswordHasherOptions
    {
        CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
        IterationCount = IterationCount
    }));

    public string HashPassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new ArgumentException("Parola boş olamaz.", nameof(password));
        }

        return _passwordHasher.HashPassword(UserPlaceholder, password);
    }

    public PasswordVerificationStatus VerifyPassword(string passwordHash, string password)
    {
        if (string.IsNullOrWhiteSpace(passwordHash) || string.IsNullOrEmpty(password))
        {
            return PasswordVerificationStatus.Failed;
        }

        PasswordVerificationResult result;
        try
        {
            result = _passwordHasher.VerifyHashedPassword(UserPlaceholder, passwordHash, password);
        }
        catch (FormatException)
        {
            // Base64 olmayan özetler: bozuk kayıt, doğrulama başarısız sayılır.
            return PasswordVerificationStatus.Failed;
        }

        return result switch
        {
            PasswordVerificationResult.Success => PasswordVerificationStatus.Success,
            PasswordVerificationResult.SuccessRehashNeeded => PasswordVerificationStatus.SuccessRehashNeeded,
            _ => PasswordVerificationStatus.Failed
        };
    }
}
