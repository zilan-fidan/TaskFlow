using TaskFlow.Application.Common;

namespace TaskFlow.Infrastructure.Tests.Common;

public class LocalDateTimeConverterTests
{
    // Orta Avrupa benzeri, işletim sisteminden bağımsız saat dilimi: UTC+1, yaz saatinde UTC+2.
    // 2026'da yaz saati 29 Mart 02:00'de başlar (02:00–03:00 yaşanmaz), 25 Ekim 03:00'te biter (02:00–03:00 iki kez yaşanır).
    private static readonly TimeZoneInfo DaylightZone = TimeZoneInfo.CreateCustomTimeZone(
        "TaskFlow/Test-DST",
        TimeSpan.FromHours(1),
        "Test DST",
        "Test Standart",
        "Test Yaz",
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue.Date,
                DateTime.MaxValue.Date,
                TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday))
        ]);

    private static readonly TimeZoneInfo FixedZone =
        TimeZoneInfo.CreateCustomTimeZone("TaskFlow/Test-Fixed", TimeSpan.FromHours(3), "Test +3", "Test +3");

    [Theory]
    [InlineData(2026, 1, 15, 10, 0, 2026, 1, 15, 9, 0)]  // Standart saat (UTC+1)
    [InlineData(2026, 7, 1, 10, 0, 2026, 7, 1, 8, 0)]    // Yaz saati (UTC+2)
    public void TryToUtc_RegularTime_ConvertsWithZoneOffset(
        int y, int mo, int d, int h, int mi, int ey, int emo, int ed, int eh, int emi)
    {
        var converted = LocalDateTimeConverter.TryToUtc(new DateTime(y, mo, d, h, mi, 0), DaylightZone, out var utc);

        Assert.True(converted);
        Assert.Equal(new DateTime(ey, emo, ed, eh, emi, 0, DateTimeKind.Utc), utc);
        Assert.Equal(DateTimeKind.Utc, utc.Kind);
    }

    [Fact]
    public void TryToUtc_FixedOffsetZone_Converts()
    {
        var converted = LocalDateTimeConverter.TryToUtc(new DateTime(2026, 12, 21, 18, 0, 0), FixedZone, out var utc);

        Assert.True(converted);
        Assert.Equal(new DateTime(2026, 12, 21, 15, 0, 0, DateTimeKind.Utc), utc);
    }

    [Fact]
    public void TryToUtc_SkippedTimeDuringSpringForward_ReturnsFalse()
    {
        var converted = LocalDateTimeConverter.TryToUtc(new DateTime(2026, 3, 29, 2, 30, 0), DaylightZone, out var utc);

        Assert.False(converted);
        Assert.Equal(default, utc);
    }

    [Fact]
    public void TryToUtc_AmbiguousTimeDuringFallBack_UsesEarlierInstant()
    {
        var converted = LocalDateTimeConverter.TryToUtc(new DateTime(2026, 10, 25, 2, 30, 0), DaylightZone, out var utc);

        Assert.True(converted);
        // İlk 02:30 yaz saatindedir (UTC+2): 00:30Z. İkinci 02:30 01:30Z olurdu.
        Assert.Equal(new DateTime(2026, 10, 25, 0, 30, 0, DateTimeKind.Utc), utc);
    }

    [Fact]
    public void TryToUtc_LocalKindValue_IsTreatedAsWallClock()
    {
        var local = DateTime.SpecifyKind(new DateTime(2026, 12, 21, 18, 0, 0), DateTimeKind.Local);

        var converted = LocalDateTimeConverter.TryToUtc(local, FixedZone, out var utc);

        Assert.True(converted);
        Assert.Equal(new DateTime(2026, 12, 21, 15, 0, 0, DateTimeKind.Utc), utc);
    }

    [Fact]
    public void TryToUtc_UtcValue_Throws()
    {
        var value = new DateTime(2026, 12, 21, 18, 0, 0, DateTimeKind.Utc);

        Assert.Throws<ArgumentException>(() => LocalDateTimeConverter.TryToUtc(value, FixedZone, out _));
    }

    [Fact]
    public void TryToUtc_NullZone_Throws()
    {
        Assert.Throws<ArgumentNullException>(() =>
            LocalDateTimeConverter.TryToUtc(new DateTime(2026, 12, 21), null!, out _));
    }

    [Theory]
    [InlineData(DateTimeKind.Utc)]
    [InlineData(DateTimeKind.Unspecified)] // SQLite'tan türü belirtilmeden gelen UTC değerler
    public void ToLocalWallClock_ReturnsUnspecifiedLocalTime(DateTimeKind kind)
    {
        var utc = DateTime.SpecifyKind(new DateTime(2026, 7, 1, 8, 0, 0), kind);

        var local = LocalDateTimeConverter.ToLocalWallClock(utc, DaylightZone);

        Assert.Equal(new DateTime(2026, 7, 1, 10, 0, 0), local);
        Assert.Equal(DateTimeKind.Unspecified, local.Kind);
    }

    [Fact]
    public void ToLocalWallClock_LocalValue_Throws()
    {
        var value = DateTime.SpecifyKind(new DateTime(2026, 7, 1, 8, 0, 0), DateTimeKind.Local);

        Assert.Throws<ArgumentException>(() => LocalDateTimeConverter.ToLocalWallClock(value, DaylightZone));
    }

    [Theory]
    [InlineData(2026, 1, 15, 9, 0)]
    [InlineData(2026, 7, 1, 8, 0)]
    [InlineData(2026, 10, 25, 0, 30)] // Belirsiz saatin ilk gerçekleşmesi geri dönüşte korunur.
    public void RoundTrip_PreservesUtcInstant(int y, int mo, int d, int h, int mi)
    {
        var original = new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Utc);

        var local = LocalDateTimeConverter.ToLocalWallClock(original, DaylightZone);
        var converted = LocalDateTimeConverter.TryToUtc(local, DaylightZone, out var utc);

        Assert.True(converted);
        Assert.Equal(original, utc);
    }
}
