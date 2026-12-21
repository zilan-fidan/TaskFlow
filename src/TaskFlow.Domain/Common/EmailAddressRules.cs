using System.Net.Mail;

namespace TaskFlow.Domain.Common;

/// <summary>
/// E-posta adresleri için tek kural kaynağı. UserAccount ve uygulama servisleri
/// normalizasyon ve biçim kontrolünü buradan yapar.
/// </summary>
public static class EmailAddressRules
{
    /// <summary>Baştaki ve sondaki boşlukları siler, adresi küçük harfe çevirir (ToLowerInvariant).</summary>
    public static string Normalize(string email)
    {
        ArgumentNullException.ThrowIfNull(email);
        return email.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Normalize edilmiş adresin geçerli bir çıplak e-posta adresi olup olmadığını kontrol eder.
    /// MailAddress "Ad &lt;adres&gt;" biçimini de kabul ettiği için yalnızca çıplak adres eşleşmesine izin verilir.
    /// </summary>
    public static bool IsValidNormalized(string normalizedEmail) =>
        !string.IsNullOrWhiteSpace(normalizedEmail)
        && MailAddress.TryCreate(normalizedEmail, out var address)
        && address.Address == normalizedEmail;
}
