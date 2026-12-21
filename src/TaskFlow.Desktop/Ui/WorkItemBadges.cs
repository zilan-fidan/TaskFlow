using TaskFlow.Domain.Enums;

namespace TaskFlow.Desktop.Ui;

/// <summary>Görev durumu ve önceliği için rozet renkleri (yazı rengi, zemin rengi).</summary>
internal static class WorkItemBadges
{
    public static (Color Fore, Color Back) Status(WorkItemStatus status) => status switch
    {
        WorkItemStatus.Todo => (UiPalette.Muted, UiPalette.NeutralBackground),
        WorkItemStatus.InProgress => (UiPalette.Blue, UiPalette.InfoBackground),
        WorkItemStatus.Done => (UiPalette.Success, UiPalette.SuccessBackground),
        _ => (UiPalette.Muted, UiPalette.NeutralBackground)
    };

    public static (Color Fore, Color Back) Priority(WorkItemPriority priority) => priority switch
    {
        WorkItemPriority.Low => (UiPalette.Muted, UiPalette.NeutralBackground),
        WorkItemPriority.Medium => (UiPalette.Warning, UiPalette.WarningBackground),
        WorkItemPriority.High => (UiPalette.Error, UiPalette.ErrorBackground),
        _ => (UiPalette.Muted, UiPalette.NeutralBackground)
    };
}
