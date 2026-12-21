namespace TaskFlow.Application.Interfaces.AI;

/// <summary>
/// Sağlayıcıya gönderilebilecek verinin tamamı: yalnızca seçilen projenin adı ve açıklaması, kullanıcının isteği
/// ve öneri sayısı. Kullanıcı bilgisi, veritabanı kimliği veya başka projelere ait veri bilerek bulunmaz.
/// </summary>
public sealed class TaskSuggestionPrompt
{
    public TaskSuggestionPrompt(string projectName, string? projectDescription, string goal, int count)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectName);
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        ProjectName = projectName;
        ProjectDescription = string.IsNullOrWhiteSpace(projectDescription) ? null : projectDescription;
        Goal = goal;
        Count = count;
    }

    public string ProjectName { get; }
    public string? ProjectDescription { get; }
    public string Goal { get; }
    public int Count { get; }

    /// <summary>İçerik kazara loglanmasın diye proje adı, açıklama ve istek ToString çıktısına dahil edilmez.</summary>
    public override string ToString() => $"{nameof(TaskSuggestionPrompt)} {{ Count = {Count} }}";
}
