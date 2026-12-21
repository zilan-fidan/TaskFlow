namespace TaskFlow.Application.Interfaces.Persistence;

/// <summary>Tamamlanmamış görevlerin teslim tarihi bazında sayıları; veritabanında hesaplanır.</summary>
public sealed record DeadlineCountsReadModel(int OverdueCount, int DueSoonCount);
