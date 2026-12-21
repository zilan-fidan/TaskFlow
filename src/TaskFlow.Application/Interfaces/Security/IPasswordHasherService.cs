namespace TaskFlow.Application.Interfaces.Security;

/// <summary>
/// Parola özetleme sözleşmesi. Uygulamalar parolayı veya özeti loglamamalıdır.
/// Parola olduğu gibi kullanılır; baştaki ve sondaki boşluklar parolanın parçasıdır.
/// </summary>
public interface IPasswordHasherService
{
    /// <summary>Rastgele salt ile yeni bir özet üretir. Boş parola reddedilir.</summary>
    string HashPassword(string password);

    /// <summary>
    /// Parolayı kayıtlı özetle karşılaştırır. Yanlış parola, boş değerler ve
    /// bozuk özetler için istisna fırlatmaz, <see cref="PasswordVerificationStatus.Failed"/> döndürür.
    /// </summary>
    PasswordVerificationStatus VerifyPassword(string passwordHash, string password);
}
