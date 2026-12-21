namespace TaskFlow.Application.DTOs.Dashboard;

/// <summary>Proje ilerlemesi. <see cref="CompletionRate"/> 0–100 arasıdır; görevsiz projede 0'dır.</summary>
public sealed record ProjectProgressDto(
    Guid ProjectId,
    string ProjectName,
    int TotalWorkItems,
    int DoneCount,
    double CompletionRate);
