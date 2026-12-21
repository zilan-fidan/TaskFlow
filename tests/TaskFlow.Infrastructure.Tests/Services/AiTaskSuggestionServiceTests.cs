using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.DTOs.AI;
using TaskFlow.Application.Interfaces.AI;
using TaskFlow.Application.Services;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;
using TaskFlow.Infrastructure.AI;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Persistence.Repositories;
using TaskFlow.Infrastructure.Tests.AI;
using TaskFlow.Infrastructure.Tests.TestDoubles;

namespace TaskFlow.Infrastructure.Tests.Services;

public class AiTaskSuggestionServiceTests : SqliteDatabaseTestBase
{
    private readonly FakeTaskSuggestionProvider _provider = new();

    private sealed class ServiceScope : IAsyncDisposable
    {
        public required TaskFlowDbContext Context { get; init; }
        public required CommandCountingInterceptor Commands { get; init; }
        public required AiTaskSuggestionService Service { get; init; }

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private ServiceScope CreateServiceScope(ITaskSuggestionProvider? provider = null)
    {
        var commands = new CommandCountingInterceptor();
        var options = new DbContextOptionsBuilder<TaskFlowDbContext>()
            .UseSqlite(Connection)
            .AddInterceptors(commands)
            .Options;
        var context = new TaskFlowDbContext(options);
        return new ServiceScope
        {
            Context = context,
            Commands = commands,
            Service = new AiTaskSuggestionService(new ProjectRepository(context), provider ?? _provider)
        };
    }

    private async Task<(UserAccount Owner, Project Project)> SeedOwnerWithProjectAsync(
        string email = "owner@example.com",
        string name = "Mobil Uygulama",
        string? description = "iOS ve Android için müşteri uygulaması")
    {
        var owner = new UserAccount("Ayşe Yılmaz", email, "AQAAAAIAAWF0-gizli-hash");
        var project = new Project(owner.Id, name, description);
        await using var context = CreateContext();
        context.AddRange(owner, project);
        await context.SaveChangesAsync();
        return (owner, project);
    }

    private static GenerateTaskSuggestionsRequest Request(Guid projectId, string goal = "İlk sürüm için görevler", int count = 3) =>
        new(projectId, goal, count);

    private void ProviderReturns(params RawTaskSuggestion[] suggestions) =>
        _provider.Result = TaskSuggestionProviderResult.Success(suggestions);

    // Successful suggestion

    [Fact]
    public async Task GenerateSuggestionsAsync_ValidRequest_ReturnsValidatedSuggestions()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        ProviderReturns(
            new RawTaskSuggestion("  Giriş ekranını tasarla  ", "  E-posta ve parola alanları olsun.  ", "High"),
            new RawTaskSuggestion("Push bildirimlerini kur", "   ", "medium"),
            new RawTaskSuggestion("Mağaza açıklamasını yaz", null, "LOW"));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id));

        // Assert
        Assert.Equal(TaskSuggestionStatus.Success, result.Status);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(
            [
                new TaskSuggestionDto("Giriş ekranını tasarla", "E-posta ve parola alanları olsun.", WorkItemPriority.High),
                new TaskSuggestionDto("Push bildirimlerini kur", null, WorkItemPriority.Medium),
                new TaskSuggestionDto("Mağaza açıklamasını yaz", null, WorkItemPriority.Low)
            ],
            result.Suggestions);
    }

    [Fact]
    public async Task GenerateSuggestionsAsync_SendsOnlyProjectNameDescriptionGoalAndCount()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id, "  Test planı hazırla  ", 4));

        // Assert
        var prompt = Assert.Single(_provider.Prompts);
        Assert.Equal("Mobil Uygulama", prompt.ProjectName);
        Assert.Equal("iOS ve Android için müşteri uygulaması", prompt.ProjectDescription);
        Assert.Equal("Test planı hazırla", prompt.Goal);
        Assert.Equal(4, prompt.Count);
        Assert.Equal(
            ["Count", "Goal", "ProjectDescription", "ProjectName"],
            typeof(TaskSuggestionPrompt).GetProperties().Select(p => p.Name).Order());
    }

    [Fact]
    public async Task GenerateSuggestionsAsync_WithGeminiProvider_RequestContainsNoUserDataIdsOrOtherProjects()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var otherProject = new Project(owner.Id, "Gizli Diğer Proje", "Başka projenin açıklaması");
        var workItem = new WorkItem(project.Id, "Mevcut görev başlığı");
        await using (var seed = CreateContext())
        {
            seed.AddRange(otherProject, workItem);
            await seed.SaveChangesAsync();
        }

        var handler = StubHttpMessageHandler.Returning(HttpStatusCode.OK,
            GeminiResponses.Suggestions(("API uç noktalarını belgeleyin", "Swagger açıklamalarını tamamla.", "Medium")));
        var gemini = new GeminiTaskSuggestionProvider(new HttpClient(handler), new GeminiOptions("test-key-not-real"));
        await using var scope = CreateServiceScope(gemini);

        // Act
        var result = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id, "Belgeleme işleri", 2));

        // Assert
        Assert.Equal(TaskSuggestionStatus.Success, result.Status);
        Assert.Equal("API uç noktalarını belgeleyin", Assert.Single(result.Suggestions).Title);

        var body = Assert.Single(handler.Requests).Body!;
        using var json = JsonDocument.Parse(body);
        var input = json.RootElement.GetProperty("input").GetString()!;
        Assert.Contains("Mobil Uygulama", input);
        Assert.Contains("iOS ve Android için müşteri uygulaması", input);
        Assert.Contains("Belgeleme işleri", input);

        string[] forbidden =
        [
            owner.Id.ToString(), project.Id.ToString(), otherProject.Id.ToString(), workItem.Id.ToString(),
            owner.Email, owner.DisplayName, owner.PasswordHash,
            otherProject.Name, otherProject.Description!, workItem.Title
        ];
        Assert.All(forbidden, value => Assert.DoesNotContain(value, body, StringComparison.OrdinalIgnoreCase));
    }

    // Count

    [Fact]
    public async Task GenerateSuggestionsAsync_WithoutCount_UsesDefaultOfThree()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.GenerateSuggestionsAsync(owner.Id, new GenerateTaskSuggestionsRequest(project.Id, "Görevler"));

        // Assert
        Assert.Equal(3, Assert.Single(_provider.Prompts).Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task GenerateSuggestionsAsync_CountAtBoundary_IsAccepted(int count)
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id, count: count));

        // Assert
        Assert.Equal(TaskSuggestionStatus.Success, result.Status);
        Assert.Equal(count, Assert.Single(_provider.Prompts).Count);
    }

    [Fact]
    public async Task GenerateSuggestionsAsync_ProviderReturnsMoreThanCount_ReturnsFirstCount()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        ProviderReturns([.. Enumerable.Range(1, 4).Select(i => new RawTaskSuggestion($"Görev {i}", "A", "Low"))]);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id, count: 2));

        // Assert
        Assert.Equal(["Görev 1", "Görev 2"], result.Suggestions.Select(s => s.Title));
    }

    // Invalid input

    public static TheoryData<Guid?, Guid?, string, int> InvalidRequests => new()
    {
        { Guid.Empty, null, "Hedef", 3 },
        { null, Guid.Empty, "Hedef", 3 },
        { null, null, "", 3 },
        { null, null, "   ", 3 },
        { null, null, new string('a', GenerateTaskSuggestionsRequest.MaxGoalLength + 1), 3 },
        { null, null, "Hedef", 0 },
        { null, null, "Hedef", 6 },
        { null, null, "Hedef", -1 }
    };

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task GenerateSuggestionsAsync_InvalidInput_ReturnsInvalidInputWithoutQueryOrProviderCall(
        Guid? ownerOverride, Guid? projectOverride, string goal, int count)
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GenerateSuggestionsAsync(
            ownerOverride ?? owner.Id,
            new GenerateTaskSuggestionsRequest(projectOverride ?? project.Id, goal, count));

        // Assert
        Assert.Equal(TaskSuggestionStatus.InvalidInput, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Empty(result.Suggestions);
        Assert.Empty(_provider.Prompts);
        Assert.Empty(scope.Commands.Commands);
    }

    [Fact]
    public async Task GenerateSuggestionsAsync_GoalWithSurroundingWhitespaceAtLimit_IsAccepted()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();
        var goal = $"  {new string('a', GenerateTaskSuggestionsRequest.MaxGoalLength)}  ";

        // Act
        var result = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id, goal));

        // Assert
        Assert.Equal(TaskSuggestionStatus.Success, result.Status);
    }

    [Fact]
    public async Task GenerateSuggestionsAsync_NullRequest_Throws()
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(() => scope.Service.GenerateSuggestionsAsync(Guid.NewGuid(), null!));
    }

    // Ownership

    [Fact]
    public async Task GenerateSuggestionsAsync_OtherUsersProject_ReturnsSameNotFoundAsMissingWithoutProviderCall()
    {
        // Arrange
        var (owner, _) = await SeedOwnerWithProjectAsync("owner@example.com");
        var (_, foreignProject) = await SeedOwnerWithProjectAsync("stranger@example.com", "Yabancı Proje");
        await using var scope = CreateServiceScope();

        // Act
        var foreign = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(foreignProject.Id));
        var missing = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(Guid.CreateVersion7()));

        // Assert
        Assert.Equal(TaskSuggestionStatus.NotFound, foreign.Status);
        Assert.Equal(missing.Status, foreign.Status);
        Assert.Equal(missing.ErrorMessage, foreign.ErrorMessage);
        Assert.Empty(foreign.Suggestions);
        Assert.Empty(_provider.Prompts);
    }

    // Provider failures

    [Theory]
    [InlineData(TaskSuggestionStatus.NotConfigured)]
    [InlineData(TaskSuggestionStatus.AuthenticationFailed)]
    [InlineData(TaskSuggestionStatus.QuotaExceeded)]
    [InlineData(TaskSuggestionStatus.Timeout)]
    [InlineData(TaskSuggestionStatus.NetworkError)]
    [InlineData(TaskSuggestionStatus.ServiceUnavailable)]
    [InlineData(TaskSuggestionStatus.RequestRejected)]
    [InlineData(TaskSuggestionStatus.InvalidResponse)]
    public async Task GenerateSuggestionsAsync_ProviderFailure_ReturnsSameStatusWithReadableMessage(TaskSuggestionStatus status)
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        _provider.Result = TaskSuggestionProviderResult.Failure(status);
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id));

        // Assert
        Assert.Equal(status, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Empty(result.Suggestions);
    }

    [Fact]
    public async Task GenerateSuggestionsAsync_MissingApiKey_ReturnsNotConfiguredWithoutHttpCall()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var handler = StubHttpMessageHandler.Returning(HttpStatusCode.OK);
        var gemini = new GeminiTaskSuggestionProvider(new HttpClient(handler), GeminiOptions.FromEnvironment(_ => null));
        await using var scope = CreateServiceScope(gemini);

        // Act
        var result = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id));

        // Assert
        Assert.Equal(TaskSuggestionStatus.NotConfigured, result.Status);
        Assert.Contains("GEMINI_API_KEY", result.ErrorMessage);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GenerateSuggestionsAsync_ConnectionFailure_ReturnsNetworkErrorWithoutRawDetails()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var handler = StubHttpMessageHandler.Throwing(new HttpRequestException("socket 10.0.0.1:443 ayrıntısı"));
        var gemini = new GeminiTaskSuggestionProvider(new HttpClient(handler), new GeminiOptions("test-key-not-real"));
        await using var scope = CreateServiceScope(gemini);

        // Act
        var result = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id));

        // Assert
        Assert.Equal(TaskSuggestionStatus.NetworkError, result.Status);
        Assert.DoesNotContain("10.0.0.1", result.ErrorMessage);
        Assert.DoesNotContain("test-key-not-real", result.ErrorMessage);
    }

    [Fact]
    public async Task GenerateSuggestionsAsync_InvalidGeminiJson_ReturnsInvalidResponse()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var handler = StubHttpMessageHandler.Returning(HttpStatusCode.OK, GeminiResponses.Interaction("{bozuk json"));
        var gemini = new GeminiTaskSuggestionProvider(new HttpClient(handler), new GeminiOptions("test-key-not-real"));
        await using var scope = CreateServiceScope(gemini);

        // Act
        var result = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id));

        // Assert
        Assert.Equal(TaskSuggestionStatus.InvalidResponse, result.Status);
        Assert.DoesNotContain("bozuk", result.ErrorMessage);
    }

    // Validation of untrusted AI output

    [Fact]
    public async Task GenerateSuggestionsAsync_DropsSuggestionsViolatingDomainRules()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        var maxTitle = new string('B', WorkItem.MaxTitleLength);
        var maxDescription = new string('d', WorkItem.MaxDescriptionLength);
        ProviderReturns(
            new RawTaskSuggestion(null, "A", "Low"),
            new RawTaskSuggestion("   ", "A", "Low"),
            new RawTaskSuggestion(new string('B', WorkItem.MaxTitleLength + 1), "A", "Low"),
            new RawTaskSuggestion("Satır\nsonu", "A", "Low"),
            new RawTaskSuggestion("Uzun açıklama", new string('d', WorkItem.MaxDescriptionLength + 1), "Low"),
            new RawTaskSuggestion("Bilinmeyen öncelik", "A", "Urgent"),
            new RawTaskSuggestion("Sayısal öncelik", "A", "2"),
            new RawTaskSuggestion("Önceliksiz", "A", null),
            new RawTaskSuggestion($"  {maxTitle}  ", $" {maxDescription} ", " High "),
            new RawTaskSuggestion(maxTitle.ToLowerInvariant(), "Tekrar", "Low"),
            new RawTaskSuggestion("Geçerli", "A", "Medium"));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id, count: 5));

        // Assert
        Assert.Equal(TaskSuggestionStatus.Success, result.Status);
        Assert.Equal(
            [
                new TaskSuggestionDto(maxTitle, maxDescription, WorkItemPriority.High),
                new TaskSuggestionDto("Geçerli", "A", WorkItemPriority.Medium)
            ],
            result.Suggestions);

        // Her öneri Domain tarafından da kabul edilir.
        Assert.All(result.Suggestions, s => _ = new WorkItem(project.Id, s.Title, s.Description, s.Priority));
    }

    [Fact]
    public async Task GenerateSuggestionsAsync_NoValidSuggestions_ReturnsInvalidResponse()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        ProviderReturns(new RawTaskSuggestion("", "A", "Low"), new RawTaskSuggestion("Başlık", "A", "Kritik"));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id));

        // Assert
        Assert.Equal(TaskSuggestionStatus.InvalidResponse, result.Status);
        Assert.Empty(result.Suggestions);
    }

    [Fact]
    public async Task GenerateSuggestionsAsync_EmptySuggestionList_ReturnsInvalidResponse()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        ProviderReturns();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id));

        // Assert
        Assert.Equal(TaskSuggestionStatus.InvalidResponse, result.Status);
    }

    // Persistence

    [Fact]
    public async Task GenerateSuggestionsAsync_DoesNotPersistSuggestions()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id));

        // Assert
        Assert.Equal(TaskSuggestionStatus.Success, result.Status);
        Assert.All(scope.Commands.Commands, command => Assert.StartsWith("SELECT", command.TrimStart()));
        Assert.DoesNotContain(scope.Context.ChangeTracker.Entries(), e => e.State != EntityState.Unchanged);
        Assert.Equal(0, await ExecuteScalarAsync("SELECT COUNT(*) FROM WorkItems"));
    }

    [Fact]
    public async Task GenerateSuggestionsAsync_WithCanceledToken_ThrowsOperationCanceled()
    {
        // Arrange
        var (owner, project) = await SeedOwnerWithProjectAsync();
        await using var scope = CreateServiceScope();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scope.Service.GenerateSuggestionsAsync(owner.Id, Request(project.Id), new CancellationToken(canceled: true)));
        Assert.Empty(_provider.Prompts);
    }
}
