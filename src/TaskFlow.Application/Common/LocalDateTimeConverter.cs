namespace TaskFlow.Application.Common;

/// <summary>
/// Kullanıcının girdiği duvar saati (yerel tarih/saat) ile UTC arasında güvenli dönüşüm.
/// <list type="bullet">
/// <item>Yaz saati ileri alınırken atlanan (var olmayan) yerel saatler reddedilir; kullanıcıdan başka saat istenir.</item>
/// <item>Yaz saati geri alınırken iki kez yaşanan (belirsiz) yerel saatlerde ilk gerçekleşen an seçilir;
/// teslim tarihi için daha erken olan an güvenli taraftır.</item>
/// </list>
/// Saat dilimi parametre olarak alınır; böylece dönüşümler işletim sisteminden bağımsız test edilebilir.
/// </summary>
public static class LocalDateTimeConverter
{
    /// <summary>
    /// Duvar saatini <paramref name="zone"/> saat dilimine göre UTC'ye çevirir.
    /// Yerel saat bu dilimde hiç yaşanmıyorsa false döner.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="localWallClock"/> UTC türündeyse.</exception>
    public static bool TryToUtc(DateTime localWallClock, TimeZoneInfo zone, out DateTime utc)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (localWallClock.Kind == DateTimeKind.Utc)
        {
            throw new ArgumentException("Yerel duvar saati bekleniyor; UTC değer verilemez.", nameof(localWallClock));
        }

        var wallClock = DateTime.SpecifyKind(localWallClock, DateTimeKind.Unspecified);

        if (zone.IsInvalidTime(wallClock))
        {
            utc = default;
            return false;
        }

        if (zone.IsAmbiguousTime(wallClock))
        {
            // En büyük fark (yaz saati) en erken UTC anına karşılık gelir.
            var offset = zone.GetAmbiguousTimeOffsets(wallClock).Max();
            utc = DateTime.SpecifyKind(wallClock - offset, DateTimeKind.Utc);
            return true;
        }

        utc = TimeZoneInfo.ConvertTimeToUtc(wallClock, zone);
        return true;
    }

    /// <summary>
    /// UTC zamanı <paramref name="zone"/> saat dilimindeki duvar saatine çevirir (Kind: Unspecified).
    /// Veritabanından türü belirtilmeden gelen değerler UTC kabul edilir.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="utc"/> Local türündeyse.</exception>
    public static DateTime ToLocalWallClock(DateTime utc, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (utc.Kind == DateTimeKind.Local)
        {
            throw new ArgumentException("UTC değer bekleniyor; yerel saat verilemez.", nameof(utc));
        }

        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        return DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
    }
}
