using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.Common;

/// <summary>Görev durumlarının kullanıcıya gösterilen Türkçe adları.</summary>
internal static class WorkItemStatusNames
{
    public static string ToTurkish(this WorkItemStatus status) => status switch
    {
        WorkItemStatus.Todo => "Yapılacak",
        WorkItemStatus.InProgress => "Devam Ediyor",
        WorkItemStatus.Done => "Tamamlandı",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Tanımsız görev durumu.")
    };
}
