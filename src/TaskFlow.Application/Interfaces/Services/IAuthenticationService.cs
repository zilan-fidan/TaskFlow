using TaskFlow.Application.DTOs.Auth;

namespace TaskFlow.Application.Interfaces.Services;

public interface IAuthenticationService
{
    /// <summary>
    /// Yeni kullanıcı kaydeder. Geçersiz girdi ve kayıtlı e-posta (eşzamanlı kayıt dahil) için
    /// ilgili durumu döndürür. Beklenmeyen kalıcılık hataları istisna olarak yukarı iletilir.
    /// EmailAlreadyExists sonucundan sonra aynı çalışma kapsamı yeniden kullanılmamalıdır.
    /// </summary>
    Task<AuthenticationResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Kullanıcıyı doğrular. Bulunamayan kullanıcı ve yanlış parola için aynı
    /// <see cref="AuthenticationStatus.InvalidCredentials"/> sonucu döner.
    /// </summary>
    Task<AuthenticationResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);
}
