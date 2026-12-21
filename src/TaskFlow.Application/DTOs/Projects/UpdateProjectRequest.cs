namespace TaskFlow.Application.DTOs.Projects;

/// <summary>Projenin adını ve açıklamasını birlikte değiştirir; boş açıklama mevcut açıklamayı temizler.</summary>
public sealed record UpdateProjectRequest
{
    public required string Name { get; init; }
    public string? Description { get; init; }
}
