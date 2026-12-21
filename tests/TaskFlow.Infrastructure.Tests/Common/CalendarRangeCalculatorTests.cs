using TaskFlow.Application.Common;

namespace TaskFlow.Infrastructure.Tests.Common;

public class CalendarRangeCalculatorTests
{
    // Orta Avrupa benzeri: UTC+1, yaz saatinde UTC+2 (2026: 29 Mart 02:00 ileri, 25 Ekim 03:00 geri).
    private static readonly TimeZoneInfo DaylightZone = CreateDaylightZone(
        "TaskFlow/Test-CET",
        start: TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
        end: TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday));

    // Gece yarısında geçiş yapan dilim: 1 Nisan 00:00'da ileri (00:00–00:59 yaşanmaz),
    // 1 Ekim 01:00'de geri (00:00–00:59 iki kez yaşanır). UTC-3, yazın UTC-2.
    private static readonly TimeZoneInfo MidnightZone = TimeZoneInfo.CreateCustomTimeZone(
        "TaskFlow/Test-Midnight",
        TimeSpan.FromHours(-3),
        "Test Midnight",
        "Test Standart",
        "Test Yaz",
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue.Date,
                DateTime.MaxValue.Date,
                TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 4, 1),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 10, 1))
        ]);

    private static readonly TimeZoneInfo FixedZone =
        TimeZoneInfo.CreateCustomTimeZone("TaskFlow/Test-Istanbul", TimeSpan.FromHours(3), "Test +3", "Test +3");

    [Fact]
    public void ToUtcRange_FixedOffsetMonthGrid_ConvertsBothBoundaries()
    {
        // Aralık 2026 ay görünümü (pazartesi başlangıçlı): 30 Kasım – 4 Ocak (hariç).
        var (start, end) = CalendarRangeCalculator.ToUtcRange(
            new DateTime(2026, 11, 30), new DateTime(2027, 1, 4), FixedZone);

        Assert.Equal(new DateTime(2026, 11, 29, 21, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2027, 1, 3, 21, 0, 0, DateTimeKind.Utc), end);
        Assert.Equal(DateTimeKind.Utc, start.Kind);
        Assert.Equal(DateTimeKind.Utc, end.Kind);
    }

    [Fact]
    public void ToUtcRange_AcrossSpringForward_EndUsesSummerOffset()
    {
        // Mart 2026 ay görünümü: 23 Şubat (UTC+1) – 6 Nisan (UTC+2).
        var (start, end) = CalendarRangeCalculator.ToUtcRange(
            new DateTime(2026, 2, 23), new DateTime(2026, 4, 6), DaylightZone);

        Assert.Equal(new DateTime(2026, 2, 22, 23, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2026, 4, 5, 22, 0, 0, DateTimeKind.Utc), end);
        // 42 yerel gün, 1 saat eksik: sabit 24 saat varsayılmaz.
        Assert.Equal(TimeSpan.FromDays(42) - TimeSpan.FromHours(1), end - start);
    }

    [Fact]
    public void ToUtcRange_WeekContainingFallBack_Is169Hours()
    {
        // 19 Ekim (pazartesi) – 26 Ekim 2026: 25 Ekim'de saat geri alınır.
        var (start, end) = CalendarRangeCalculator.ToUtcRange(
            new DateTime(2026, 10, 19), new DateTime(2026, 10, 26), DaylightZone);

        Assert.Equal(new DateTime(2026, 10, 18, 22, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2026, 10, 25, 23, 0, 0, DateTimeKind.Utc), end);
        Assert.Equal(TimeSpan.FromHours(169), end - start);
    }

    [Fact]
    public void LocalBoundaryToUtc_SkippedMidnight_MovesToFirstValidLocalTime()
    {
        // 1 Nisan 00:00 yaşanmaz; gün 01:00 (UTC-2) = 03:00Z'de başlar.
        var utc = CalendarRangeCalculator.LocalBoundaryToUtc(new DateTime(2026, 4, 1), MidnightZone);

        Assert.Equal(new DateTime(2026, 4, 1, 3, 0, 0, DateTimeKind.Utc), utc);
    }

    [Fact]
    public void LocalBoundaryToUtc_SkippedMidnight_DoesNotLosePreviousDayTail()
    {
        // 31 Mart'ın son anı (23:59, UTC-3) 02:59Z; 1 Nisan sınırı ondan bir dakika sonra olmalı.
        var lastMinuteOfMarch31 = CalendarRangeCalculator.LocalBoundaryToUtc(new DateTime(2026, 3, 31, 23, 59, 0), MidnightZone);
        var april1 = CalendarRangeCalculator.LocalBoundaryToUtc(new DateTime(2026, 4, 1), MidnightZone);

        Assert.Equal(TimeSpan.FromMinutes(1), april1 - lastMinuteOfMarch31);
    }

    [Fact]
    public void LocalBoundaryToUtc_AmbiguousMidnight_UsesFirstOccurrence()
    {
        // 1 Ekim 00:00 iki kez yaşanır: ilk kez yaz saatinde (UTC-2) = 02:00Z.
        var utc = CalendarRangeCalculator.LocalBoundaryToUtc(new DateTime(2026, 10, 1), MidnightZone);

        Assert.Equal(new DateTime(2026, 10, 1, 2, 0, 0, DateTimeKind.Utc), utc);
    }

    [Fact]
    public void ToUtcRange_DayWithSkippedMidnight_Is23Hours()
    {
        var (start, end) = CalendarRangeCalculator.ToUtcRange(new DateTime(2026, 4, 1), new DateTime(2026, 4, 2), MidnightZone);

        Assert.Equal(TimeSpan.FromHours(23), end - start);
    }

    [Fact]
    public void ToUtcRange_DayWithAmbiguousNextMidnight_EndsAtFirstOccurrence()
    {
        // 30 Eylül günü, 1 Ekim'in ilk 00:00'ında biter (yaz saati): 24 saat.
        var (start, end) = CalendarRangeCalculator.ToUtcRange(new DateTime(2026, 9, 30), new DateTime(2026, 10, 1), MidnightZone);

        Assert.Equal(new DateTime(2026, 9, 30, 2, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2026, 10, 1, 2, 0, 0, DateTimeKind.Utc), end);
    }

    [Fact]
    public void ToUtcRange_AdjacentRanges_ShareBoundaryWithoutGapOrOverlap()
    {
        var (_, firstEnd) = CalendarRangeCalculator.ToUtcRange(new DateTime(2026, 3, 23), new DateTime(2026, 3, 30), DaylightZone);
        var (secondStart, _) = CalendarRangeCalculator.ToUtcRange(new DateTime(2026, 3, 30), new DateTime(2026, 4, 6), DaylightZone);

        Assert.Equal(firstEnd, secondStart);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ToUtcRange_EndNotAfterStart_Throws(int days)
    {
        var start = new DateTime(2026, 12, 1);

        Assert.Throws<ArgumentException>(() => CalendarRangeCalculator.ToUtcRange(start, start.AddDays(days), FixedZone));
    }

    [Fact]
    public void ToUtcRange_UtcKindValues_Throw()
    {
        var start = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        Assert.Throws<ArgumentException>(() => CalendarRangeCalculator.ToUtcRange(start, start.AddDays(7), FixedZone));
    }

    [Fact]
    public void ToUtcRange_NullZone_Throws()
    {
        Assert.Throws<ArgumentNullException>(() =>
            CalendarRangeCalculator.ToUtcRange(new DateTime(2026, 12, 1), new DateTime(2026, 12, 8), null!));
    }

    [Theory]
    [InlineData(14, 0, 14, 30)]  // normal: 30 dakika
    [InlineData(23, 45, 0, 0)]   // gün sonunu geçmez: 24:00'da biter
    [InlineData(0, 0, 0, 30)]    // gece yarısı teslim aynı günde kalır
    public void MarkerEnd_StaysWithinSameLocalDay(int hour, int minute, int endHour, int endMinute)
    {
        var due = new DateTime(2026, 12, 21, hour, minute, 0);

        var end = CalendarRangeCalculator.MarkerEnd(due, CalendarRangeCalculator.DefaultMarkerDuration);

        var expectedDay = endHour == 0 && endMinute == 0 && hour != 0 ? due.Date.AddDays(1) : due.Date;
        Assert.Equal(expectedDay.AddHours(endHour).AddMinutes(endMinute), end);
        Assert.True(end <= due.Date.AddDays(1));
        Assert.True(end >= due);
    }

    [Fact]
    public void MarkerEnd_NegativeDuration_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CalendarRangeCalculator.MarkerEnd(new DateTime(2026, 12, 21, 10, 0, 0), TimeSpan.FromMinutes(-1)));
    }

    private static TimeZoneInfo CreateDaylightZone(
        string id, TimeZoneInfo.TransitionTime start, TimeZoneInfo.TransitionTime end) =>
        TimeZoneInfo.CreateCustomTimeZone(
            id,
            TimeSpan.FromHours(1),
            id,
            "Test Standart",
            "Test Yaz",
            [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1), start, end)]);
}
