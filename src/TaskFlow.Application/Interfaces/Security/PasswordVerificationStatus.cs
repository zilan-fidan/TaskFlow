namespace TaskFlow.Application.Interfaces.Security;

public enum PasswordVerificationStatus
{
    /// <summary>Parola yanlış veya kayıtlı özet geçersiz.</summary>
    Failed = 0,

    /// <summary>Parola doğru.</summary>
    Success = 1,

    /// <summary>
    /// Parola doğru, ancak özet eski bir biçimde veya daha düşük iterasyonla üretilmiş.
    /// Çağıran taraf parolayı yeniden hashleyip kaydetmelidir.
    /// </summary>
    SuccessRehashNeeded = 2
}
