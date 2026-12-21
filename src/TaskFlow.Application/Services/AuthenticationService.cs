using TaskFlow.Application.DTOs.Auth;
using TaskFlow.Application.Exceptions;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Application.Interfaces.Security;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Domain.Common;
using TaskFlow.Domain.Entities;

namespace TaskFlow.Application.Services;

/// <summary>
/// Kayıt ve giriş işlemleri. Bir örnek tek bir çalışma kapsamına (DI scope) aittir.
/// <see cref="RegisterAsync"/> yinelenen e-posta nedeniyle başarısız olduktan sonra eklenmeye
/// çalışılan kullanıcı kapsamın change tracker'ında kalır; bu kapsam ve aynı kapsamdaki
/// repository/Unit of Work yeniden kullanılmamalı, yeni işlem için yeni kapsam açılmalıdır.
/// </summary>
public sealed class AuthenticationService : IAuthenticationService
{
    public const int MinimumPasswordLength = 15;
    public const int MaximumPasswordLength = 128;

    private readonly IUserAccountRepository _userAccounts;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPasswordHasherService _passwordHasher;

    // Bulunamayan kullanıcıda da bir doğrulama yapılarak yanıt süresinin
    // kullanıcının var olup olmadığını belli etmesi önlenir.
    private readonly Lazy<string> _dummyPasswordHash;

    public AuthenticationService(
        IUserAccountRepository userAccounts,
        IUnitOfWork unitOfWork,
        IPasswordHasherService passwordHasher)
    {
        _userAccounts = userAccounts;
        _unitOfWork = unitOfWork;
        _passwordHasher = passwordHasher;
        _dummyPasswordHash = new Lazy<string>(() => _passwordHasher.HashPassword(Guid.NewGuid().ToString("N")));
    }

    public async Task<AuthenticationResult> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.DisplayName))
        {
            return AuthenticationResult.InvalidInput("Ad boş olamaz.");
        }

        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return AuthenticationResult.InvalidInput("E-posta adresi boş olamaz.");
        }

        var normalizedEmail = EmailAddressRules.Normalize(request.Email);
        if (!EmailAddressRules.IsValidNormalized(normalizedEmail))
        {
            return AuthenticationResult.InvalidInput("E-posta adresi geçerli bir biçimde değil.");
        }

        var passwordError = ValidateNewPassword(request.Password);
        if (passwordError is not null)
        {
            return AuthenticationResult.InvalidInput(passwordError);
        }

        var existingUser = await _userAccounts.GetByEmailAsync(normalizedEmail, cancellationToken);
        if (existingUser is not null)
        {
            return AuthenticationResult.EmailAlreadyExists();
        }

        cancellationToken.ThrowIfCancellationRequested();
        var passwordHash = _passwordHasher.HashPassword(request.Password);
        var user = new UserAccount(request.DisplayName, normalizedEmail, passwordHash);

        await _userAccounts.AddAsync(user, cancellationToken);

        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateEmailException)
        {
            // Ön kontrolden sonra aynı e-postayla eşzamanlı bir kayıt tamamlanmış.
            // Bu kapsam artık yeniden kullanılmamalıdır (sınıf açıklamasına bakınız).
            return AuthenticationResult.EmailAlreadyExists();
        }

        return AuthenticationResult.Success(ToDto(user));
    }

    public async Task<AuthenticationResult> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
        {
            return AuthenticationResult.InvalidInput("E-posta adresi ve parola gereklidir.");
        }

        var normalizedEmail = EmailAddressRules.Normalize(request.Email);
        var user = await _userAccounts.GetByEmailAsync(normalizedEmail, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        if (user is null)
        {
            _passwordHasher.VerifyPassword(_dummyPasswordHash.Value, request.Password);
            return AuthenticationResult.InvalidCredentials();
        }

        var verification = _passwordHasher.VerifyPassword(user.PasswordHash, request.Password);

        switch (verification)
        {
            case PasswordVerificationStatus.Success:
                return AuthenticationResult.Success(ToDto(user));

            case PasswordVerificationStatus.SuccessRehashNeeded:
                user.ChangePasswordHash(_passwordHasher.HashPassword(request.Password));
                await _unitOfWork.SaveChangesAsync(cancellationToken);
                return AuthenticationResult.Success(ToDto(user));

            default:
                return AuthenticationResult.InvalidCredentials();
        }
    }

    /// <summary>
    /// Uzunluk Unicode kod noktası olarak sayılır; parola kırpılmaz ve
    /// karakter türü zorunluluğu yoktur.
    /// </summary>
    private static string? ValidateNewPassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            return "Parola boş olamaz veya yalnızca boşluktan oluşamaz.";
        }

        var length = password.EnumerateRunes().Count();
        if (length < MinimumPasswordLength || length > MaximumPasswordLength)
        {
            return $"Parola {MinimumPasswordLength}-{MaximumPasswordLength} karakter uzunluğunda olmalıdır.";
        }

        return null;
    }

    private static AuthenticatedUserDto ToDto(UserAccount user) =>
        new(user.Id, user.DisplayName, user.Email);
}
