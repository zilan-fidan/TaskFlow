using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Projects;

namespace TaskFlow.Application.Interfaces.Services;

/// <summary>
/// Proje yönetimi. Tüm işlemler çağıran kullanıcının <c>ownerId</c> değeriyle sınırlıdır;
/// bulunamayan ve başka kullanıcıya ait projeler aynı <see cref="ServiceResultStatus.NotFound"/> sonucunu verir.
/// Beklenmeyen kalıcılık hataları istisna olarak iletilir.
/// </summary>
public interface IProjectService
{
    Task<ServiceResult<ProjectDto>> CreateProjectAsync(
        Guid ownerId,
        CreateProjectRequest request,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ProjectDto>> GetProjectAsync(
        Guid ownerId,
        Guid projectId,
        CancellationToken cancellationToken = default);

    /// <summary>Kullanıcının projelerini oluşturulma tarihine göre sıralı döndürür.</summary>
    Task<ServiceResult<IReadOnlyList<ProjectDto>>> GetProjectsAsync(
        Guid ownerId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ProjectDto>> UpdateProjectAsync(
        Guid ownerId,
        Guid projectId,
        UpdateProjectRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Projeyi ve bağlı görevlerini siler.</summary>
    Task<ServiceResult> DeleteProjectAsync(
        Guid ownerId,
        Guid projectId,
        CancellationToken cancellationToken = default);
}
