using TaskFlow.Domain.Enums;

namespace TaskFlow.Desktop.Ui;

/// <summary>Arayüzde gösterilen Türkçe adlar (durum adları Application'daki WorkItemStatusNames'ten gelir).</summary>
internal static class DisplayNames
{
    public static string Priority(WorkItemPriority priority) => priority switch
    {
        WorkItemPriority.Low => "Düşük",
        WorkItemPriority.Medium => "Orta",
        WorkItemPriority.High => "Yüksek",
        _ => priority.ToString()
    };
}
