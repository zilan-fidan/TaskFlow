using TaskFlow.Application.Interfaces.AI;

namespace TaskFlow.Infrastructure.Tests.TestDoubles;

/// <summary>Test sağlayıcısı: gelen istemleri kaydeder ve önceden belirlenen sonucu döndürür.</summary>
public sealed class FakeTaskSuggestionProvider : ITaskSuggestionProvider
{
    private readonly List<TaskSuggestionPrompt> _prompts = [];

    public TaskSuggestionProviderResult Result { get; set; } = TaskSuggestionProviderResult.Success(
    [
        new RawTaskSuggestion("Gereksinimleri belirle", "Paydaşlarla görüşüp listeyi çıkar.", "High")
    ]);

    public IReadOnlyList<TaskSuggestionPrompt> Prompts => _prompts;

    public Task<TaskSuggestionProviderResult> GenerateAsync(
        TaskSuggestionPrompt prompt,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _prompts.Add(prompt);
        return Task.FromResult(Result);
    }
}
