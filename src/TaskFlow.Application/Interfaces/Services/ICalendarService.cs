using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Calendar;

namespace TaskFlow.Application.Interfaces.Services;

/// <summary>Salt okunur takvim sorguları; hiçbir değişiklik kaydetmez.</summary>
public interface ICalendarService
{
    /// <summary>
    /// Bitiş tarihi [<paramref name="startUtc"/>, <paramref name="endExclusiveUtc"/>) aralığındaki
    /// kullanıcı görevlerini, tüm durumlar dahil, DueAtUtc ve ardından Id sırasıyla döndürür.
    /// İki tarih de <see cref="DateTimeKind.Utc"/> olmalı ve başlangıç bitişten önce olmalıdır.
    /// <paramref name="projectId"/> verilirse proje kullanıcıya ait olmalıdır; değilse NotFound döner.
    /// </summary>
    Task<ServiceResult<IReadOnlyList<CalendarEventDto>>> GetEventsAsync(
        Guid ownerId,
        DateTime startUtc,
        DateTime endExclusiveUtc,
        Guid? projectId = null,
        CancellationToken cancellationToken = default);
}
