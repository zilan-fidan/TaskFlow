using TaskFlow.Application.DTOs.Projects;
using TaskFlow.Desktop.Ui;

namespace TaskFlow.Desktop.Views;

/// <summary>
/// Proje tablosunun satırı. <see cref="Id"/> yalnızca seçili projeyi servise iletmek için tutulur; tabloda
/// sütunu yoktur. Tarih sütunları <see cref="UiFormats"/> metnini gösterir, sıralama UTC değerlerle yapılır.
/// </summary>
public sealed class ProjectRow
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }

    /// <summary>Düzenleme formuna aktarılan tam açıklama (tabloda gösterilmez).</summary>
    public string? Description { get; init; }

    /// <summary>Tabloda gösterilen tek satırlık açıklama.</summary>
    public required string DescriptionPreview { get; init; }

    public required string CreatedAt { get; init; }
    public required DateTime CreatedAtUtc { get; init; }
    public required string UpdatedAt { get; init; }
    public required DateTime UpdatedAtUtc { get; init; }

    public static ProjectRow From(ProjectDto project) => new()
    {
        Id = project.Id,
        Name = project.Name,
        Description = project.Description,
        DescriptionPreview = ToSingleLine(project.Description),
        CreatedAt = UiFormats.LocalDateTime(project.CreatedAtUtc),
        CreatedAtUtc = project.CreatedAtUtc,
        UpdatedAt = UiFormats.LocalDateTime(project.UpdatedAtUtc),
        UpdatedAtUtc = project.UpdatedAtUtc
    };

    private static string ToSingleLine(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? string.Empty
            : string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
