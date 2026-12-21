using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Projects;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Domain.Entities;

namespace TaskFlow.Application.Services;

public sealed class ProjectService : IProjectService
{
    private const string ProjectNotFoundMessage = "Proje bulunamadı.";
    private const string OwnerNotFoundMessage = "Kullanıcı bulunamadı.";
    private const string InvalidOwnerMessage = "Kullanıcı kimliği geçersiz.";
    private const string InvalidProjectIdMessage = "Proje kimliği geçersiz.";

    private readonly IProjectRepository _projects;
    private readonly IUserAccountRepository _userAccounts;
    private readonly IUnitOfWork _unitOfWork;

    public ProjectService(
        IProjectRepository projects,
        IUserAccountRepository userAccounts,
        IUnitOfWork unitOfWork)
    {
        _projects = projects;
        _userAccounts = userAccounts;
        _unitOfWork = unitOfWork;
    }

    public async Task<ServiceResult<ProjectDto>> CreateProjectAsync(
        Guid ownerId,
        CreateProjectRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (ownerId == Guid.Empty)
        {
            return ServiceResult<ProjectDto>.InvalidInput(InvalidOwnerMessage);
        }

        var validationError = ValidateProjectText(request.Name, request.Description);
        if (validationError is not null)
        {
            return ServiceResult<ProjectDto>.InvalidInput(validationError);
        }

        var owner = await _userAccounts.GetByIdAsync(ownerId, cancellationToken);
        if (owner is null)
        {
            return ServiceResult<ProjectDto>.NotFound(OwnerNotFoundMessage);
        }

        var project = new Project(ownerId, request.Name, request.Description);
        await _projects.AddAsync(project, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return ServiceResult<ProjectDto>.Success(ToDto(project));
    }

    public async Task<ServiceResult<ProjectDto>> GetProjectAsync(
        Guid ownerId,
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var idError = ValidateIds(ownerId, projectId);
        if (idError is not null)
        {
            return ServiceResult<ProjectDto>.InvalidInput(idError);
        }

        var project = await _projects.GetByIdAsync(ownerId, projectId, cancellationToken);

        return project is null
            ? ServiceResult<ProjectDto>.NotFound(ProjectNotFoundMessage)
            : ServiceResult<ProjectDto>.Success(ToDto(project));
    }

    public async Task<ServiceResult<IReadOnlyList<ProjectDto>>> GetProjectsAsync(
        Guid ownerId,
        CancellationToken cancellationToken = default)
    {
        if (ownerId == Guid.Empty)
        {
            return ServiceResult<IReadOnlyList<ProjectDto>>.InvalidInput(InvalidOwnerMessage);
        }

        var projects = await _projects.ListByOwnerAsync(ownerId, cancellationToken);
        IReadOnlyList<ProjectDto> dtos = projects.Select(ToDto).ToList();

        return ServiceResult<IReadOnlyList<ProjectDto>>.Success(dtos);
    }

    public async Task<ServiceResult<ProjectDto>> UpdateProjectAsync(
        Guid ownerId,
        Guid projectId,
        UpdateProjectRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var idError = ValidateIds(ownerId, projectId);
        if (idError is not null)
        {
            return ServiceResult<ProjectDto>.InvalidInput(idError);
        }

        var validationError = ValidateProjectText(request.Name, request.Description);
        if (validationError is not null)
        {
            return ServiceResult<ProjectDto>.InvalidInput(validationError);
        }

        var project = await _projects.GetByIdAsync(ownerId, projectId, cancellationToken);
        if (project is null)
        {
            return ServiceResult<ProjectDto>.NotFound(ProjectNotFoundMessage);
        }

        // Domain aynı değerlerde değişiklik yapmaz; EF de değişiklik yoksa veritabanına yazmaz.
        project.Update(request.Name, request.Description);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return ServiceResult<ProjectDto>.Success(ToDto(project));
    }

    public async Task<ServiceResult> DeleteProjectAsync(
        Guid ownerId,
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var idError = ValidateIds(ownerId, projectId);
        if (idError is not null)
        {
            return ServiceResult.InvalidInput(idError);
        }

        var project = await _projects.GetByIdAsync(ownerId, projectId, cancellationToken);
        if (project is null)
        {
            return ServiceResult.NotFound(ProjectNotFoundMessage);
        }

        _projects.Remove(project);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return ServiceResult.Success();
    }

    private static string? ValidateIds(Guid ownerId, Guid projectId)
    {
        if (ownerId == Guid.Empty)
        {
            return InvalidOwnerMessage;
        }

        return projectId == Guid.Empty ? InvalidProjectIdMessage : null;
    }

    /// <summary>
    /// Domain ile aynı kurallar: metinler kırpıldıktan sonra ölçülür, sınırlar Project sınıfından gelir.
    /// Domain bu kuralları ayrıca uygular; bu ön kontrol istisna yerine InvalidInput döndürmek içindir.
    /// </summary>
    private static string? ValidateProjectText(string? name, string? description)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Proje adı boş olamaz.";
        }

        if (name.Trim().Length > Project.MaxNameLength)
        {
            return $"Proje adı en fazla {Project.MaxNameLength} karakter olabilir.";
        }

        if (description is not null && description.Trim().Length > Project.MaxDescriptionLength)
        {
            return $"Proje açıklaması en fazla {Project.MaxDescriptionLength} karakter olabilir.";
        }

        return null;
    }

    private static ProjectDto ToDto(Project project) =>
        new(project.Id, project.Name, project.Description, project.CreatedAtUtc, project.UpdatedAtUtc);
}
