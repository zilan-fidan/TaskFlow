namespace TaskFlow.Application.Interfaces.Persistence;

/// <summary>Bir projenin durum bazında görev sayıları; veritabanında hesaplanır.</summary>
public sealed record ProjectWorkItemCountsReadModel(
    Guid ProjectId,
    string ProjectName,
    int TotalCount,
    int TodoCount,
    int InProgressCount,
    int DoneCount);
