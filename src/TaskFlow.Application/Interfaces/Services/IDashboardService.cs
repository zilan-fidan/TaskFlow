using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Dashboard;

namespace TaskFlow.Application.Interfaces.Services;

/// <summary>Salt okunur Dashboard özeti; hiçbir değişiklik kaydetmez.</summary>
public interface IDashboardService
{
    /// <summary>
    /// Kullanıcının proje ve görev istatistiklerini döndürür. Done olmayan görevlerden teslim tarihi şu an veya
    /// öncesinde olanlar Overdue, sonraki 24 saat içinde (24. saat dahil) olanlar DueSoon sayılır.
    /// Yaklaşan görevler: sonraki 7 gün içindeki (şu an hariç, 7. gün dahil) en yakın 5 tamamlanmamış görev.
    /// </summary>
    Task<ServiceResult<DashboardSummaryDto>> GetSummaryAsync(Guid ownerId, CancellationToken cancellationToken = default);
}
