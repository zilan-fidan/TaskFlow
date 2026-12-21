using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.Interfaces.Persistence;

/// <summary>Daha önce üretilmiş bir otomatik teslim tarihi bildiriminin kimliği (görev, tür, teslim tarihi).</summary>
public sealed record DeadlineReminderKey(Guid WorkItemId, NotificationType Type, DateTime ReminderDueAtUtc);
