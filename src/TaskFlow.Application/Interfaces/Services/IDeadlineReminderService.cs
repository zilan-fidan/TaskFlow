using TaskFlow.Application.Common;

namespace TaskFlow.Application.Interfaces.Services;

/// <summary>Teslim tarihi yaklaşan veya geçen görevler için otomatik bildirim üretir.</summary>
public interface IDeadlineReminderService
{
    /// <summary>
    /// Kullanıcının Done olmayan görevlerini değerlendirir: teslim tarihi şu an veya öncesindeyse Overdue,
    /// sonraki 24 saat içindeyse (24. saat dahil) DueSoon bildirimi üretir. Aynı görev, teslim tarihi ve tür
    /// için tekrar bildirim üretmez; teslim tarihi değişirse yeni tarih için yeniden üretir.
    /// Oluşturulan yeni bildirim sayısını döndürür.
    /// </summary>
    /// <exception cref="Exceptions.DuplicateDeadlineReminderException">
    /// Eşzamanlı bir üretim aynı bildirimi önce kaydettiyse. Bu çağrının hiçbir bildirimi kaydedilmez;
    /// çalışma kapsamı atılmalı ve gerekirse yeni bir kapsamda tekrar denenmelidir.
    /// </exception>
    Task<ServiceResult<int>> GenerateAsync(Guid ownerId, CancellationToken cancellationToken = default);
}
