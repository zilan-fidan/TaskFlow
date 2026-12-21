namespace TaskFlow.Application.Exceptions;

/// <summary>
/// Kaydedilmek istenen kullanıcının e-posta adresi başka bir hesapta zaten kayıtlı olduğunda
/// kalıcılık katmanı tarafından fırlatılır. Veritabanı türünden bağımsızdır; asıl hata
/// <see cref="Exception.InnerException"/> içinde korunur. Mesaj e-posta adresini içermez.
/// </summary>
public sealed class DuplicateEmailException : Exception
{
    public DuplicateEmailException()
        : base("Bu e-posta adresiyle kayıtlı bir hesap zaten var.")
    {
    }

    public DuplicateEmailException(Exception innerException)
        : base("Bu e-posta adresiyle kayıtlı bir hesap zaten var.", innerException)
    {
    }
}
