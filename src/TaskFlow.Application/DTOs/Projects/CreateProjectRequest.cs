namespace TaskFlow.Application.DTOs.Projects;

public sealed record CreateProjectRequest
{
    public required string Name { get; init; }
    public string? Description { get; init; }
}
