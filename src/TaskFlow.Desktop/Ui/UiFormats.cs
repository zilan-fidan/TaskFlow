using System.Globalization;

namespace TaskFlow.Desktop.Ui;

internal static class UiFormats
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Örnek: %62,5 (yuvarlama yalnızca gösterim içindir).</summary>
    public static string Percent(double value) => "%" + value.ToString("0.#", Culture);

    /// <summary>UTC zamanı kullanıcının yerel saatiyle gösterir. Örnek: 21.12.2026 14:30</summary>
    public static string LocalDateTime(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("dd.MM.yyyy HH:mm", Culture);
}
