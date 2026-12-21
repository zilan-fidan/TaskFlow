using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.Interfaces.Persistence;

/// <summary>
/// Bitiş tarihi olan bir görevin, proje adıyla birlikte tek sorguda okunan salt okunur görünümü.
/// Entity değildir ve izlenmez.
/// </summary>
public sealed record DueWorkItemReadModel(
    Guid WorkItemId,
    Guid ProjectId,
    string ProjectName,
    string Title,
    WorkItemStatus Status,
    WorkItemPriority Priority,
    DateTime DueAtUtc);
