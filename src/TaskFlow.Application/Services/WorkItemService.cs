using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.WorkItems;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.Services;

public sealed class WorkItemService : IWorkItemService
{
    private const string WorkItemNotFoundMessage = "Görev bulunamadı.";
    private const string ProjectNotFoundMessage = "Proje bulunamadı.";
    private const string InvalidOwnerMessage = "Kullanıcı kimliği geçersiz.";
    private const string InvalidProjectIdMessage = "Proje kimliği geçersiz.";
    private const string InvalidWorkItemIdMessage = "Görev kimliği geçersiz.";

    private readonly IWorkItemRepository _workItems;
    private readonly IProjectRepository _projects;
    private readonly IUnitOfWork _unitOfWork;

    public WorkItemService(
        IWorkItemRepository workItems,
        IProjectRepository projects,
        IUnitOfWork unitOfWork)
    {
        _workItems = workItems;
        _projects = projects;
        _unitOfWork = unitOfWork;
    }

    public async Task<ServiceResult<WorkItemDto>> CreateWorkItemAsync(
        Guid ownerId,
        CreateWorkItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var error = ValidateIds(ownerId, (request.ProjectId, InvalidProjectIdMessage))
            ?? ValidateDetails(request.Title, request.Description, request.Priority, request.DueAtUtc);
        if (error is not null)
        {
            return ServiceResult<WorkItemDto>.InvalidInput(error);
        }

        var project = await _projects.GetByIdAsync(ownerId, request.ProjectId, cancellationToken);
        if (project is null)
        {
            return ServiceResult<WorkItemDto>.NotFound(ProjectNotFoundMessage);
        }

        var position = await GetNextTodoPositionAsync(ownerId, project.Id, cancellationToken);
        var workItem = new WorkItem(
            project.Id,
            request.Title,
            request.Description,
            request.Priority,
            request.DueAtUtc,
            position);

        await _workItems.AddAsync(workItem, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return ServiceResult<WorkItemDto>.Success(ToDto(workItem));
    }

    public async Task<ServiceResult<WorkItemDto>> GetWorkItemAsync(
        Guid ownerId,
        Guid workItemId,
        CancellationToken cancellationToken = default)
    {
        var error = ValidateIds(ownerId, (workItemId, InvalidWorkItemIdMessage));
        if (error is not null)
        {
            return ServiceResult<WorkItemDto>.InvalidInput(error);
        }

        var workItem = await _workItems.GetByIdAsync(ownerId, workItemId, cancellationToken);

        return workItem is null
            ? ServiceResult<WorkItemDto>.NotFound(WorkItemNotFoundMessage)
            : ServiceResult<WorkItemDto>.Success(ToDto(workItem));
    }

    public async Task<ServiceResult<IReadOnlyList<WorkItemDto>>> GetProjectWorkItemsAsync(
        Guid ownerId,
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var error = ValidateIds(ownerId, (projectId, InvalidProjectIdMessage));
        if (error is not null)
        {
            return ServiceResult<IReadOnlyList<WorkItemDto>>.InvalidInput(error);
        }

        // Boş proje ile bulunamayan/başkasına ait projeyi ayırt etmek için önce proje doğrulanır.
        var project = await _projects.GetByIdAsync(ownerId, projectId, cancellationToken);
        if (project is null)
        {
            return ServiceResult<IReadOnlyList<WorkItemDto>>.NotFound(ProjectNotFoundMessage);
        }

        var workItems = await _workItems.ListByProjectAsync(ownerId, projectId, cancellationToken);
        return ServiceResult<IReadOnlyList<WorkItemDto>>.Success(ToDtos(workItems));
    }

    public async Task<ServiceResult<IReadOnlyList<WorkItemDto>>> GetAllWorkItemsAsync(
        Guid ownerId,
        CancellationToken cancellationToken = default)
    {
        if (ownerId == Guid.Empty)
        {
            return ServiceResult<IReadOnlyList<WorkItemDto>>.InvalidInput(InvalidOwnerMessage);
        }

        var workItems = await _workItems.ListByOwnerAsync(ownerId, cancellationToken);
        return ServiceResult<IReadOnlyList<WorkItemDto>>.Success(ToDtos(workItems));
    }

    public async Task<ServiceResult<WorkItemDto>> UpdateWorkItemAsync(
        Guid ownerId,
        Guid workItemId,
        UpdateWorkItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Tüm girdiler entity'ye dokunmadan önce doğrulanır; böylece Domain metotları
        // kısmi güncelleme bırakacak şekilde istisna fırlatamaz.
        var error = ValidateIds(ownerId, (workItemId, InvalidWorkItemIdMessage))
            ?? ValidateDetails(request.Title, request.Description, request.Priority, request.DueAtUtc);
        if (error is not null)
        {
            return ServiceResult<WorkItemDto>.InvalidInput(error);
        }

        var workItem = await _workItems.GetByIdAsync(ownerId, workItemId, cancellationToken);
        if (workItem is null)
        {
            return ServiceResult<WorkItemDto>.NotFound(WorkItemNotFoundMessage);
        }

        workItem.UpdateDetails(request.Title, request.Description, request.DueAtUtc);
        workItem.ChangePriority(request.Priority);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return ServiceResult<WorkItemDto>.Success(ToDto(workItem));
    }

    public async Task<ServiceResult> DeleteWorkItemAsync(
        Guid ownerId,
        Guid workItemId,
        CancellationToken cancellationToken = default)
    {
        var error = ValidateIds(ownerId, (workItemId, InvalidWorkItemIdMessage));
        if (error is not null)
        {
            return ServiceResult.InvalidInput(error);
        }

        var workItem = await _workItems.GetByIdAsync(ownerId, workItemId, cancellationToken);
        if (workItem is null)
        {
            return ServiceResult.NotFound(WorkItemNotFoundMessage);
        }

        _workItems.Remove(workItem);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return ServiceResult.Success();
    }

    /// <summary>
    /// Todo sütunundaki en büyük Position değerinin bir fazlası; sütun boşsa 0.
    /// Eşzamanlı eklemelerde aynı değer oluşabilir; bu durumda repository sıralaması Id ile kararlı kalır.
    /// </summary>
    private async Task<int> GetNextTodoPositionAsync(Guid ownerId, Guid projectId, CancellationToken cancellationToken)
    {
        var projectWorkItems = await _workItems.ListByProjectAsync(ownerId, projectId, cancellationToken);

        return projectWorkItems
            .Where(workItem => workItem.Status == WorkItemStatus.Todo)
            .Select(workItem => (int?)workItem.Position)
            .Max() is { } maxPosition
                ? maxPosition + 1
                : 0;
    }

    private static string? ValidateIds(Guid ownerId, (Guid Id, string ErrorMessage) entity)
    {
        if (ownerId == Guid.Empty)
        {
            return InvalidOwnerMessage;
        }

        return entity.Id == Guid.Empty ? entity.ErrorMessage : null;
    }

    /// <summary>
    /// Domain ile aynı kurallar: metinler kırpıldıktan sonra ölçülür, sınırlar WorkItem sınıfından gelir.
    /// Domain bu kuralları ayrıca uygular; bu ön kontrol istisna yerine InvalidInput döndürmek içindir.
    /// </summary>
    private static string? ValidateDetails(
        string? title,
        string? description,
        WorkItemPriority priority,
        DateTime? dueAtUtc)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return "Görev başlığı boş olamaz.";
        }

        if (title.Trim().Length > WorkItem.MaxTitleLength)
        {
            return $"Görev başlığı en fazla {WorkItem.MaxTitleLength} karakter olabilir.";
        }

        if (description is not null && description.Trim().Length > WorkItem.MaxDescriptionLength)
        {
            return $"Görev açıklaması en fazla {WorkItem.MaxDescriptionLength} karakter olabilir.";
        }

        if (!Enum.IsDefined(priority))
        {
            return "Görev önceliği geçersiz.";
        }

        if (dueAtUtc is { Kind: DateTimeKind.Unspecified })
        {
            return "Bitiş tarihinin saat türü belirtilmelidir (UTC veya yerel saat).";
        }

        return null;
    }

    private static IReadOnlyList<WorkItemDto> ToDtos(IEnumerable<WorkItem> workItems) =>
        workItems.Select(ToDto).ToList();

    private static WorkItemDto ToDto(WorkItem workItem) =>
        new(
            workItem.Id,
            workItem.ProjectId,
            workItem.Title,
            workItem.Description,
            workItem.Status,
            workItem.Priority,
            workItem.DueAtUtc,
            workItem.Position,
            workItem.CreatedAtUtc,
            workItem.UpdatedAtUtc,
            workItem.CompletedAtUtc);
}
