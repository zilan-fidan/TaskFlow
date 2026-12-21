namespace TaskFlow.Application.Exceptions;

/// <summary>
/// Aynı kullanıcı, görev, tür ve teslim tarihi için zaten kayıtlı bir hatırlatma bildirimi varken
/// yenisi kaydedilmek istendiğinde kalıcılık katmanı tarafından fırlatılır (genellikle eşzamanlı üretim).
/// Kaydetme işleminin tamamı geri alınmıştır; çalışma kapsamı yeniden kullanılmamalıdır.
/// Veritabanından bağımsızdır; asıl hata <see cref="Exception.InnerException"/> içinde korunur.
/// </summary>
public sealed class DuplicateDeadlineReminderException : Exception
{
    public DuplicateDeadlineReminderException()
        : base("Bu görev ve teslim tarihi için hatırlatma bildirimi zaten oluşturulmuş.")
    {
    }

    public DuplicateDeadlineReminderException(Exception innerException)
        : base("Bu görev ve teslim tarihi için hatırlatma bildirimi zaten oluşturulmuş.", innerException)
    {
    }
}
