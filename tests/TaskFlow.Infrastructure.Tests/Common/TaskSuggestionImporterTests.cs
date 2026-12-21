using Microsoft.Extensions.DependencyInjection;
using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.AI;
using TaskFlow.Application.DTOs.Auth;
using TaskFlow.Application.DTOs.Projects;
using TaskFlow.Application.DTOs.WorkItems;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Domain.Enums;
using TaskFlow.Infrastructure.AI;
using TaskFlow.Infrastructure.DependencyInjection;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.Infrastructure.Tests.Common;

public sealed class TaskSuggestionImporterTests
{
    private static readonly Guid ProjectId = Guid.NewGuid();

    private static readonly TaskSuggestionDto[] Suggestions =
    [
        new("Gereksinimleri yaz", "Kapsamı netleştir", WorkItemPriority.High),
        new("Taslak tasarım", null, WorkItemPriority.Medium),
        new("Test planı", "Kabul kriterleri", WorkItemPriority.Low)
    ];

    [Fact]
    public void ToCreateRequest_CopiesFieldsAndLeavesDueDateEmpty()
    {
        var request = TaskSuggestionImporter.ToCreateRequest(ProjectId, Suggestions[0]);

        Assert.Equal(ProjectId, request.ProjectId);
        Assert.Equal("Gereksinimleri yaz", request.Title);
        Assert.Equal("Kapsamı netleştir", request.Description);
        Assert.Equal(WorkItemPriority.High, request.Priority);
        Assert.Null(request.DueAtUtc);
    }

    [Fact]
    public async Task ImportAsync_AllSucceed_CreatesInOrderOncePerSuggestion()
    {
        var calls = new List<string>();

        var summary = await TaskSuggestionImporter.ImportAsync(ProjectId, Suggestions, request =>
        {
            calls.Add(request.Title);
            return Task.FromResult(Success(request));
        });

        Assert.Equal(["Gereksinimleri yaz", "Taslak tasarım", "Test planı"], calls);
        Assert.Equal(3, summary.CreatedCount);
        Assert.Equal(0, summary.FailedCount);
        Assert.False(summary.WasStopped);
        Assert.Equal([0, 1, 2], summary.Items.Select(item => item.Index));
        Assert.All(summary.Items, item => Assert.NotNull(item.WorkItemId));
    }

    [Fact]
    public async Task ImportAsync_FailedResult_IsReportedAndOthersContinue()
    {
        var summary = await TaskSuggestionImporter.ImportAsync(ProjectId, Suggestions, request =>
            Task.FromResult(request.Title == "Taslak tasarım"
                ? ServiceResult<WorkItemDto>.InvalidInput("Başlık geçersiz.")
                : Success(request)));

        Assert.Equal(2, summary.CreatedCount);
        Assert.Equal(1, summary.FailedCount);
        var failed = Assert.Single(summary.Items, item => !item.IsCreated);
        Assert.Equal(1, failed.Index);
        Assert.Equal("Başlık geçersiz.", failed.ErrorMessage);
        Assert.Null(failed.WorkItemId);
    }

    [Fact]
    public async Task ImportAsync_Exception_BecomesGenericFailureWithoutDetailsAndOthersContinue()
    {
        var summary = await TaskSuggestionImporter.ImportAsync(ProjectId, Suggestions, request =>
            request.Title == "Gereksinimleri yaz"
                ? throw new InvalidOperationException("SQLite Error 5: database is locked")
                : Task.FromResult(Success(request)));

        var failed = summary.Items[0];
        Assert.False(failed.IsCreated);
        Assert.Equal(TaskSuggestionImporter.UnexpectedErrorMessage, failed.ErrorMessage);
        Assert.DoesNotContain("SQLite", failed.ErrorMessage);
        Assert.Equal(2, summary.CreatedCount);
    }

    [Fact]
    public async Task ImportAsync_StoppedBetweenItems_RemainingAreNotAttempted()
    {
        using var stop = new CancellationTokenSource();
        var calls = 0;

        var summary = await TaskSuggestionImporter.ImportAsync(ProjectId, Suggestions, request =>
        {
            calls++;
            stop.Cancel(); // ilk kayıt sürerken durdurma istendi
            return Task.FromResult(Success(request));
        }, stopToken: stop.Token);

        Assert.Equal(1, calls);
        var created = Assert.Single(summary.Items);
        Assert.True(created.IsCreated); // yürüyen kayıt yarıda kesilmez, sonucu bilinir
        Assert.Equal(2, summary.NotAttemptedCount);
        Assert.True(summary.WasStopped);
    }

    [Fact]
    public async Task ImportAsync_StoppedBeforeStart_CreatesNothing()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var calls = 0;

        var summary = await TaskSuggestionImporter.ImportAsync(ProjectId, Suggestions, request =>
        {
            calls++;
            return Task.FromResult(Success(request));
        }, stopToken: stop.Token);

        Assert.Equal(0, calls);
        Assert.Empty(summary.Items);
        Assert.Equal(3, summary.NotAttemptedCount);
    }

    [Fact]
    public async Task ImportAsync_ReportsEachItemAsItCompletes()
    {
        var reported = new List<TaskSuggestionImportItem>();

        var summary = await TaskSuggestionImporter.ImportAsync(
            ProjectId, Suggestions, request => Task.FromResult(Success(request)), reported.Add);

        Assert.Equal(summary.Items, reported);
    }

    [Fact]
    public async Task ImportAsync_EmptyList_DoesNothing()
    {
        var summary = await TaskSuggestionImporter.ImportAsync(
            ProjectId, [], _ => throw new InvalidOperationException("çağrılmamalı"));

        Assert.Empty(summary.Items);
        Assert.False(summary.WasStopped);
    }

    [Fact]
    public async Task ImportAsync_WithRealServices_CreatesTodoItemsWithoutDueDateInSeparateScopes()
    {
        // Arrange: gerçek SQLite veritabanı ve DI; AI sağlayıcısı kullanılmaz (API çağrısı yok).
        using var database = new TemporaryDatabaseDirectory();
        await using var provider = new ServiceCollection()
            .AddTaskFlow(database.ConnectionString(), new GeminiOptions(null))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        Assert.True((await TaskFlowDatabaseInitializer.InitializeAsync(provider)).IsSuccess);
        var operations = provider.GetRequiredService<ScopedOperationRunner>();
        var user = await operations.RunAsync<IAuthenticationService, AuthenticationResult>((auth, ct) =>
            auth.RegisterAsync(new RegisterRequest { DisplayName = "AI Test", Email = "ai-import@example.com", Password = "uzun-test-parolasi-123" }, ct));
        var ownerId = user.User!.Id;
        var project = await operations.RunAsync<IProjectService, ServiceResult<ProjectDto>>((projects, ct) =>
            projects.CreateProjectAsync(ownerId, new CreateProjectRequest { Name = "AI Projesi" }, ct));
        var projectId = project.Value!.Id;

        // Servis kuralına takılacak (çok uzun başlıklı) bir öneri, kısmi başarısızlığı gerçek servisle üretir.
        TaskSuggestionDto[] suggestions =
        [
            new("Birinci görev", "Açıklama", WorkItemPriority.High),
            new(new string('x', 200), null, WorkItemPriority.Low),
            new("Üçüncü görev", null, WorkItemPriority.Medium)
        ];
        var contexts = new List<TaskFlowDbContext>();

        // Act
        var summary = await TaskSuggestionImporter.ImportAsync(projectId, suggestions, request =>
            operations.RunAsync<IServiceProvider, ServiceResult<WorkItemDto>>((services, ct) =>
            {
                contexts.Add(services.GetRequiredService<TaskFlowDbContext>());
                return services.GetRequiredService<IWorkItemService>().CreateWorkItemAsync(ownerId, request, ct);
            }));

        // Assert
        Assert.Equal(2, summary.CreatedCount);
        Assert.False(summary.Items[1].IsCreated);
        Assert.False(string.IsNullOrWhiteSpace(summary.Items[1].ErrorMessage));
        Assert.Equal(3, contexts.Distinct().Count());

        var items = await operations.RunAsync<IWorkItemService, ServiceResult<IReadOnlyList<WorkItemDto>>>((service, ct) =>
            service.GetProjectWorkItemsAsync(ownerId, projectId, ct));
        Assert.Equal(["Birinci görev", "Üçüncü görev"], items.Value!.Select(item => item.Title));
        Assert.All(items.Value!, item =>
        {
            Assert.Equal(WorkItemStatus.Todo, item.Status);
            Assert.Null(item.DueAtUtc);
        });
        Assert.Equal(
            summary.Items.Where(item => item.IsCreated).Select(item => item.WorkItemId!.Value),
            items.Value!.Select(item => item.Id));
    }

    private static ServiceResult<WorkItemDto> Success(CreateWorkItemRequest request) =>
        ServiceResult<WorkItemDto>.Success(new WorkItemDto(
            Guid.NewGuid(), request.ProjectId, request.Title, request.Description, WorkItemStatus.Todo,
            request.Priority, request.DueAtUtc, 0, DateTime.UtcNow, DateTime.UtcNow, null));
}
