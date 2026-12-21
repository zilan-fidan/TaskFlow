using TaskFlow.Domain.Enums;

namespace TaskFlow.Desktop.Ui;

/// <summary>Bildirim türlerinin Türkçe adları ve rozet renkleri (yazı rengi, zemin rengi).</summary>
internal static class NotificationBadges
{
    public static string Name(NotificationType type) => type switch
    {
        NotificationType.DueSoon => "Teslim tarihi yaklaşıyor",
        NotificationType.Overdue => "Görev gecikti",
        NotificationType.StatusChanged => "Görev durumu değişti",
        _ => type.ToString()
    };

    /// <summary>DueSoon turuncu, Overdue kırmızı, StatusChanged mavi.</summary>
    public static (Color Fore, Color Back) Colors(NotificationType type) => type switch
    {
        NotificationType.DueSoon => (UiPalette.Warning, UiPalette.WarningBackground),
        NotificationType.Overdue => (UiPalette.Error, UiPalette.ErrorBackground),
        NotificationType.StatusChanged => (UiPalette.Blue, UiPalette.InfoBackground),
        _ => (UiPalette.Muted, UiPalette.NeutralBackground)
    };
}
