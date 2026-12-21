namespace TaskFlow.Application.Interfaces.Persistence;

/// <summary>
/// Dashboard için salt okunur istatistik sorguları. Tüm sorgular <c>ownerId</c> ile sahiplik kontrolü içerir,
/// sayımlar veritabanında yapılır ve sonuçlar izlenmez. Tarihler UTC olmalıdır.
/// </summary>
public interface IDashboardReadRepository
{
    /// <summary>
    /// Kullanıcının her projesi için (görevsizler dahil) durum bazında görev sayılarını tek sorguda döndürür.
    /// Sıralama: proje oluşturulma tarihi, ardından Id.
    /// </summary>
    Task<IReadOnlyList<ProjectWorkItemCountsReadModel>> GetProjectWorkItemCountsAsync(
        Guid ownerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Done olmayan görevlerden teslim tarihi <paramref name="nowUtc"/> veya öncesinde olanları (Overdue) ve
    /// (<paramref name="nowUtc"/>, <paramref name="dueSoonEndUtc"/>] aralığında olanları (DueSoon) tek sorguda sayar.
    /// </summary>
    Task<DeadlineCountsReadModel> GetDeadlineCountsAsync(
        Guid ownerId,
        DateTime nowUtc,
        DateTime dueSoonEndUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Done olmayan ve teslim tarihi (<paramref name="afterUtc"/>, <paramref name="untilUtc"/>] aralığında olan
    /// görevlerden en yakın <paramref name="take"/> tanesini (DueAtUtc, ardından Id) proje adıyla döndürür.
    /// </summary>
    Task<IReadOnlyList<DueWorkItemReadModel>> ListUpcomingAsync(
        Guid ownerId,
        DateTime afterUtc,
        DateTime untilUtc,
        int take,
        CancellationToken cancellationToken = default);
}
