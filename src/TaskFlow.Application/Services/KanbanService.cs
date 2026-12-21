using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Kanban;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Application.Mappings;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Application.Services;

public sealed class KanbanService : IKanbanService
{
    private const string ProjectNotFoundMessage = "Proje bulunamadı.";
    private const string WorkItemNotFoundMessage = "Görev bulunamadı.";
    private const string InvalidOwnerMessage = "Kullanıcı kimliği geçersiz.";
    private const string InvalidProjectIdMessage = "Proje kimliği geçersiz.";
    private const string InvalidWorkItemIdMessage = "Görev kimliği geçersiz.";

    private static readonly WorkItemStatus[] ColumnStatuses = Enum.GetValues<WorkItemStatus>().Order().ToArray();

    private readonly IProjectRepository _projects;
    private readonly IWorkItemRepository _workItems;
    private readonly INotificationRepository _notifications;
    private readonly IUnitOfWork _unitOfWork;

    public KanbanService(
        IProjectRepository projects,
        IWorkItemRepository workItems,
        INotificationRepository notifications,
        IUnitOfWork unitOfWork)
    {
        _projects = projects;
        _workItems = workItems;
        _notifications = notifications;
        _unitOfWork = unitOfWork;
    }

    public async Task<ServiceResult<KanbanBoardDto>> GetBoardAsync(
        Guid ownerId,
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        if (ownerId == Guid.Empty)
        {
            return ServiceResult<KanbanBoardDto>.InvalidInput(InvalidOwnerMessage);
        }

        if (projectId == Guid.Empty)
        {
            return ServiceResult<KanbanBoardDto>.InvalidInput(InvalidProjectIdMessage);
        }

        var project = await _projects.GetByIdAsync(ownerId, projectId, cancellationToken);
        if (project is null)
        {
            return ServiceResult<KanbanBoardDto>.NotFound(ProjectNotFoundMessage);
        }

        var workItems = await _workItems.ListByProjectAsync(ownerId, projectId, cancellationToken);
        return ServiceResult<KanbanBoardDto>.Success(BuildBoard(project, workItems));
    }

    public async Task<ServiceResult<KanbanBoardDto>> MoveWorkItemAsync(
        Guid ownerId,
        Guid workItemId,
        MoveWorkItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (ownerId == Guid.Empty)
        {
            return ServiceResult<KanbanBoardDto>.InvalidInput(InvalidOwnerMessage);
        }

        if (workItemId == Guid.Empty)
        {
            return ServiceResult<KanbanBoardDto>.InvalidInput(InvalidWorkItemIdMessage);
        }

        if (!Enum.IsDefined(request.TargetStatus))
        {
            return ServiceResult<KanbanBoardDto>.InvalidInput("Hedef durum geçersiz.");
        }

        if (request.TargetPosition < 0)
        {
            return ServiceResult<KanbanBoardDto>.InvalidInput("Hedef konum negatif olamaz.");
        }

        var workItem = await _workItems.GetByIdAsync(ownerId, workItemId, cancellationToken);
        if (workItem is null)
        {
            return ServiceResult<KanbanBoardDto>.NotFound(WorkItemNotFoundMessage);
        }

        var project = await _projects.GetByIdAsync(ownerId, workItem.ProjectId, cancellationToken);
        if (project is null)
        {
            return ServiceResult<KanbanBoardDto>.NotFound(WorkItemNotFoundMessage);
        }

        // Aynı context'te çalışıldığı için liste, taşınan görevin izlenen örneğini içerir.
        var projectWorkItems = await _workItems.ListByProjectAsync(ownerId, workItem.ProjectId, cancellationToken);

        var sourceStatus = workItem.Status;
        var targetStatus = request.TargetStatus;

        var targetColumn = OrderedColumn(projectWorkItems, targetStatus)
            .Where(item => item.Id != workItem.Id)
            .ToList();

        // Taşınan görev çıkarıldıktan sonra geçerli ekleme indeksleri: 0..targetColumn.Count.
        if (request.TargetPosition > targetColumn.Count)
        {
            return ServiceResult<KanbanBoardDto>.InvalidInput(
                $"Hedef konum 0 ile {targetColumn.Count} arasında olmalıdır.");
        }

        // Yeni düzen bellekte hesaplanır; entity'lere ancak tüm doğrulamalar geçtikten sonra dokunulur.
        targetColumn.Insert(request.TargetPosition, workItem);

        var sourceColumn = sourceStatus == targetStatus
            ? []
            : OrderedColumn(projectWorkItems, sourceStatus)
                .Where(item => item.Id != workItem.Id)
                .ToList();

        var hasChanges = workItem.Status != targetStatus
            || NeedsRenumbering(targetColumn)
            || NeedsRenumbering(sourceColumn);

        if (hasChanges)
        {
            var statusChanged = workItem.Status != targetStatus;

            // Done'a geçişte CompletedAtUtc atanır, Done'dan çıkışta temizlenir (Domain davranışı).
            workItem.ChangeStatus(targetStatus);
            Renumber(targetColumn);
            Renumber(sourceColumn);

            // Yalnızca sütun değişikliğinde bildirim; aynı sütunda yeniden sıralama bildirim üretmez.
            // Bildirim, taşıma ile aynı SaveChangesAsync çağrısında kaydedilir; kaydetme başarısız olursa
            // ikisi birlikte geri alınır.
            if (statusChanged)
            {
                await _notifications.AddAsync(
                    CreateStatusChangedNotification(ownerId, workItem, sourceStatus, targetStatus),
                    cancellationToken);
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return ServiceResult<KanbanBoardDto>.Success(BuildBoard(project, projectWorkItems));
    }

    private static Notification CreateStatusChangedNotification(
        Guid ownerId,
        WorkItem workItem,
        WorkItemStatus fromStatus,
        WorkItemStatus toStatus) =>
        new(
            ownerId,
            "Görev durumu değişti",
            $"\"{workItem.Title}\" görevi {fromStatus.ToTurkish()} durumundan {toStatus.ToTurkish()} durumuna taşındı.",
            NotificationType.StatusChanged,
            workItem.Id);

    private static IEnumerable<WorkItem> OrderedColumn(IEnumerable<WorkItem> workItems, WorkItemStatus status) =>
        workItems
            .Where(item => item.Status == status)
            .OrderBy(item => item.Position)
            .ThenBy(item => item.Id);

    private static bool NeedsRenumbering(IReadOnlyList<WorkItem> column) =>
        column.Where((item, index) => item.Position != index).Any();

    /// <summary>Sütundaki görevlere 0'dan başlayan kesintisiz Position değerleri verir; aynı değerler değişmez.</summary>
    private static void Renumber(IReadOnlyList<WorkItem> column)
    {
        for (var index = 0; index < column.Count; index++)
        {
            column[index].MoveTo(index);
        }
    }

    private static KanbanBoardDto BuildBoard(Project project, IReadOnlyList<WorkItem> workItems)
    {
        var columns = ColumnStatuses
            .Select(status => new KanbanColumnDto(
                status,
                OrderedColumn(workItems, status).Select(item => item.ToDto()).ToList()))
            .ToList();

        return new KanbanBoardDto(project.Id, project.Name, columns);
    }
}
