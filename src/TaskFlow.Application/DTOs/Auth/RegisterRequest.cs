namespace TaskFlow.Application.DTOs.Auth;

/// <summary>
/// Kayıt isteği. Bilerek record değildir: record'un otomatik ToString çıktısı parolayı içerirdi.
/// </summary>
public sealed class RegisterRequest
{
    public required string DisplayName { get; init; }
    public required string Email { get; init; }
    public required string Password { get; init; }

    public override string ToString() => $"{nameof(RegisterRequest)} {{ Email = {Email} }}";
}
