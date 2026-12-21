namespace TaskFlow.Application.DTOs.Auth;

/// <summary>
/// Giriş isteği. Bilerek record değildir: record'un otomatik ToString çıktısı parolayı içerirdi.
/// </summary>
public sealed class LoginRequest
{
    public required string Email { get; init; }
    public required string Password { get; init; }

    public override string ToString() => $"{nameof(LoginRequest)} {{ Email = {Email} }}";
}
