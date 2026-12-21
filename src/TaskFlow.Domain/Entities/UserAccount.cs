using System.Net.Mail;

namespace TaskFlow.Domain.Entities;

public class UserAccount
{
    public Guid Id { get; private set; }
    public string DisplayName { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    // EF Core materialization.
    private UserAccount()
    {
    }

    // passwordHash, ayrı bir hashleme servisinin ürettiği özet olmalıdır; düz metin parola verilmemelidir.
    public UserAccount(string displayName, string email, string passwordHash)
    {
        Id = Guid.CreateVersion7();
        DisplayName = NormalizeDisplayName(displayName);
        Email = NormalizeEmail(email);
        PasswordHash = EnsurePasswordHash(passwordHash);
        CreatedAtUtc = DateTime.UtcNow;
        UpdatedAtUtc = CreatedAtUtc;
    }

    public void ChangeDisplayName(string displayName)
    {
        var normalizedDisplayName = NormalizeDisplayName(displayName);

        if (normalizedDisplayName == DisplayName)
        {
            return;
        }

        DisplayName = normalizedDisplayName;
        Touch();
    }

    public void ChangePasswordHash(string passwordHash)
    {
        EnsurePasswordHash(passwordHash);

        if (passwordHash == PasswordHash)
        {
            return;
        }

        PasswordHash = passwordHash;
        Touch();
    }

    private void Touch() => UpdatedAtUtc = DateTime.UtcNow;

    private static string NormalizeDisplayName(string displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            throw new ArgumentException("Kullanıcı adı boş olamaz.", nameof(displayName));
        }

        return displayName.Trim();
    }

    private static string NormalizeEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new ArgumentException("E-posta adresi boş olamaz.", nameof(email));
        }

        var normalizedEmail = email.Trim().ToLowerInvariant();

        // MailAddress "Ad <adres>" biçimini de kabul ettiği için yalnızca çıplak adres eşleşmesine izin verilir.
        if (!MailAddress.TryCreate(normalizedEmail, out var address)
            || address.Address != normalizedEmail)
        {
            throw new ArgumentException("E-posta adresi geçerli bir biçimde değil.", nameof(email));
        }

        return normalizedEmail;
    }

    // Özet değeri olduğu gibi saklanır; kırpma veya dönüştürme yapılmaz.
    private static string EnsurePasswordHash(string passwordHash)
    {
        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new ArgumentException("Parola özeti boş olamaz.", nameof(passwordHash));
        }

        return passwordHash;
    }
}
