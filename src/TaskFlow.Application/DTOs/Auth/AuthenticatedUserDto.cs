namespace TaskFlow.Application.DTOs.Auth;

/// <summary>Kimliği doğrulanmış kullanıcının dışarıya açılan bilgileri. Parola veya özet içermez.</summary>
public sealed record AuthenticatedUserDto(Guid Id, string DisplayName, string Email);
