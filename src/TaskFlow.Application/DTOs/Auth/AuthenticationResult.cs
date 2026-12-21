namespace TaskFlow.Application.DTOs.Auth;

/// <summary>
/// Kayıt ve giriş işlemlerinin sonucu. Başarılı sonuçta <see cref="User"/> doludur;
/// diğer durumlarda <see cref="ErrorMessage"/> kullanıcıya gösterilebilecek genel bir mesaj içerir.
/// Mesajlar hiçbir zaman parola veya parola özeti içermez.
/// </summary>
public sealed class AuthenticationResult
{
    private AuthenticationResult(AuthenticationStatus status, AuthenticatedUserDto? user, string? errorMessage)
    {
        Status = status;
        User = user;
        ErrorMessage = errorMessage;
    }

    public AuthenticationStatus Status { get; }
    public AuthenticatedUserDto? User { get; }
    public string? ErrorMessage { get; }

    public bool IsSuccess => Status == AuthenticationStatus.Success;

    public static AuthenticationResult Success(AuthenticatedUserDto user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new AuthenticationResult(AuthenticationStatus.Success, user, null);
    }

    public static AuthenticationResult InvalidInput(string errorMessage) =>
        new(AuthenticationStatus.InvalidInput, null, errorMessage);

    public static AuthenticationResult EmailAlreadyExists() =>
        new(AuthenticationStatus.EmailAlreadyExists, null, "Bu e-posta adresiyle kayıtlı bir hesap zaten var.");

    public static AuthenticationResult InvalidCredentials() =>
        new(AuthenticationStatus.InvalidCredentials, null, "E-posta adresi veya parola hatalı.");
}
