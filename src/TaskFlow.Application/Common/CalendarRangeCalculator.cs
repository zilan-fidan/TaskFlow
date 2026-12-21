namespace TaskFlow.Application.Common;

/// <summary>
/// Takvimde görünen yerel tarih aralığını ICalendarService'in [başlangıç, bitiş) UTC sorgusuna çevirir ve
/// teslim anının takvimdeki görsel temsilini hesaplar. Başlangıç ve bitiş ayrı ayrı dönüştürülür; günlerin
/// 24 saat olduğu veya UTC farkının aralık boyunca sabit kaldığı varsayılmaz.
/// <list type="bullet">
/// <item>Yaz saati geçişinde yaşanmayan yerel sınır (örneğin gece yarısı atlanıyorsa), o günün gerçekte başladığı
/// ilk geçerli yerel dakikaya kaydırılır.</item>
/// <item>İki kez yaşanan yerel sınırda ilk gerçekleşen an kullanılır; böylece gün, ilk 00:00'da başlar.</item>
/// </list>
/// </summary>
public static class CalendarRangeCalculator
{
    /// <summary>Takvimde teslim anını göstermek için kullanılan varsayılan görsel süre (kalıcı değildir).</summary>
    public static readonly TimeSpan DefaultMarkerDuration = TimeSpan.FromMinutes(30);

    private static readonly TimeSpan MaxGapSearch = TimeSpan.FromDays(1);

    /// <summary>Yerel aralığı [başlangıç, bitiş) UTC aralığına çevirir (Kind: Utc).</summary>
    /// <exception cref="ArgumentException">Bitiş başlangıçtan sonra değilse veya değerler UTC türündeyse.</exception>
    public static (DateTime StartUtc, DateTime EndExclusiveUtc) ToUtcRange(
        DateTime localStart,
        DateTime localEndExclusive,
        TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (localEndExclusive <= localStart)
        {
            throw new ArgumentException("Bitiş, başlangıçtan sonra olmalıdır.", nameof(localEndExclusive));
        }

        var startUtc = LocalBoundaryToUtc(localStart, zone);
        var endUtc = LocalBoundaryToUtc(localEndExclusive, zone);
        if (endUtc <= startUtc)
        {
            throw new ArgumentException("Aralık, saat dilimi dönüşümünden sonra boş kalıyor.", nameof(localEndExclusive));
        }

        return (startUtc, endUtc);
    }

    /// <summary>
    /// Yerel bir sınırı (gün başlangıcı gibi) UTC'ye çevirir. Yaşanmayan saat ilk geçerli yerel dakikaya,
    /// belirsiz saat ilk gerçekleşen ana çevrilir.
    /// </summary>
    public static DateTime LocalBoundaryToUtc(DateTime localWallClock, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (localWallClock.Kind == DateTimeKind.Utc)
        {
            throw new ArgumentException("Yerel duvar saati bekleniyor; UTC değer verilemez.", nameof(localWallClock));
        }

        var wallClock = DateTime.SpecifyKind(localWallClock, DateTimeKind.Unspecified);

        var candidate = wallClock;
        var limit = wallClock + MaxGapSearch;
        while (candidate <= limit)
        {
            if (LocalDateTimeConverter.TryToUtc(candidate, zone, out var utc))
            {
                return utc;
            }

            // Geçiş dakika sınırlarında olur; ilk geçerli dakika, geçişin gerçekleştiği andır.
            candidate = new DateTime(candidate.Ticks - (candidate.Ticks % TimeSpan.TicksPerMinute), DateTimeKind.Unspecified)
                .AddMinutes(1);
        }

        throw new ArgumentException("Yerel sınır saat diliminde çözümlenemedi.", nameof(localWallClock));
    }

    /// <summary>
    /// Teslim anının takvimdeki görsel bitişi: başlangıçtan en fazla <paramref name="duration"/> sonra ve aynı
    /// yerel günün sonunu geçmez. Yalnızca görüntüleme içindir; görev süresi veya veritabanı değeri değildir.
    /// </summary>
    public static DateTime MarkerEnd(DateTime localDueAt, TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), "Süre negatif olamaz.");
        }

        var endOfDay = localDueAt.Date.AddDays(1);
        var end = localDueAt + duration;
        return end > endOfDay ? endOfDay : end;
    }
}
