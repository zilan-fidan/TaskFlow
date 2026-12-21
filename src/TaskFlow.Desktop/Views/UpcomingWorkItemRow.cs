namespace TaskFlow.Desktop.Views;

/// <summary>Yaklaşan görevler tablosunun satırı; yalnızca gösterilecek metinleri içerir.</summary>
public sealed class UpcomingWorkItemRow
{
    public required string Title { get; init; }
    public required string ProjectName { get; init; }
    public required string Status { get; init; }
    public required string Priority { get; init; }
    public required string DueAt { get; init; }
}
