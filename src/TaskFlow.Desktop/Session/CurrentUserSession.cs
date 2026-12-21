using TaskFlow.Application.DTOs.Auth;

namespace TaskFlow.Desktop.Session;

/// <summary>
/// Uygulama ömrü boyunca tek örnek (singleton) oturum. Bilgiler yalnızca bellekte tutulur; diske, ayarlara veya
/// loga yazılmaz. Parola, parola hash'i veya başka hassas veri saklanmaz: DTO'dan yalnızca kimlik, görünen ad
/// ve e-posta alanları kopyalanır. Tüm erişimler UI iş parçacığından yapılır.
/// </summary>
public sealed class CurrentUserSession
{
    private SessionUser? _user;

    public SessionUser? User => _user;
    public bool IsAuthenticated => _user is not null;

    /// <summary>Oturum yoksa <see cref="InvalidOperationException"/> fırlatır.</summary>
    public SessionUser RequireUser() =>
        _user ?? throw new InvalidOperationException("Bu işlem için oturum açılmış olmalıdır.");

    public void SignIn(AuthenticatedUserDto user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.Id == Guid.Empty)
        {
            throw new ArgumentException("Kullanıcı kimliği geçersiz.", nameof(user));
        }

        _user = new SessionUser(user.Id, user.DisplayName, user.Email);
    }

    public void SignOut() => _user = null;
}
