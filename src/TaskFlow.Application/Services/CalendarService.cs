using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Calendar;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Application.Interfaces.Services;

namespace TaskFlow.Application.Services;

/// <summary>Salt okunur takvim servisi; IUnitOfWork bağımlılığı yoktur ve hiçbir şey kaydetmez.</summary>
public sealed class CalendarService : ICalendarService
{
    private readonly IWorkItemRepository _workItems;
    private readonly IProjectRepository _projects;

    public CalendarService(IWorkItemRepository workItems, IProjectRepository projects)
    {
        _workItems = workItems;
        _projects = projects;
    }

    public async Task<ServiceResult<IReadOnlyList<CalendarEventDto>>> GetEventsAsync(
        Guid ownerId,
        DateTime startUtc,
        DateTime endExclusiveUtc,
        Guid? projectId = null,
        CancellationToken cancellationToken = default)
    {
        var error = Validate(ownerId, startUtc, endExclusiveUtc, projectId);
        if (error is not null)
        {
            return ServiceResult<IReadOnlyList<CalendarEventDto>>.InvalidInput(error);
        }

        if (projectId is { } filterProjectId)
        {
            var project = await _projects.GetByIdAsync(ownerId, filterProjectId, cancellationToken);
            if (project is null)
            {
                return ServiceResult<IReadOnlyList<CalendarEventDto>>.NotFound("Proje bulunamadı.");
            }
        }

        var entries = await _workItems.ListDueBetweenAsync(
            ownerId,
            startUtc,
            endExclusiveUtc,
            projectId,
            cancellationToken);

        IReadOnlyList<CalendarEventDto> events = entries
            .Select(entry => new CalendarEventDto(
                entry.WorkItemId,
                entry.ProjectId,
                entry.ProjectName,
                entry.Title,
                entry.Status,
                entry.Priority,
                entry.DueAtUtc))
            .ToList();

        return ServiceResult<IReadOnlyList<CalendarEventDto>>.Success(events);
    }

    private static string? Validate(Guid ownerId, DateTime startUtc, DateTime endExclusiveUtc, Guid? projectId)
    {
        if (ownerId == Guid.Empty)
        {
            return "Kullanıcı kimliği geçersiz.";
        }

        if (projectId == Guid.Empty)
        {
            return "Proje kimliği geçersiz.";
        }

        if (startUtc.Kind != DateTimeKind.Utc || endExclusiveUtc.Kind != DateTimeKind.Utc)
        {
            return "Başlangıç ve bitiş tarihleri UTC olmalıdır.";
        }

        if (startUtc >= endExclusiveUtc)
        {
            return "Başlangıç tarihi bitiş tarihinden önce olmalıdır.";
        }

        return null;
    }
}
