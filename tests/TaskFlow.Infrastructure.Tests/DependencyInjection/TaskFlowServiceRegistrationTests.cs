using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.AI;
using TaskFlow.Application.DTOs.Auth;
using TaskFlow.Application.DTOs.Projects;
using TaskFlow.Application.Interfaces.AI;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Application.Interfaces.Security;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Infrastructure.AI;
using TaskFlow.Infrastructure.DependencyInjection;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.Infrastructure.Tests.DependencyInjection;

public sealed class TaskFlowServiceRegistrationTests : IDisposable
{
    private readonly TemporaryDatabaseDirectory _database = new();

    public void Dispose() => _database.Dispose();

    private ServiceCollection CreateServices(string? apiKey = null)
    {
        var services = new ServiceCollection();
        services.AddTaskFlow(_database.ConnectionString(), new GeminiOptions(apiKey));
        return services;
    }

    private ServiceProvider BuildProvider(string? apiKey = null) =>
        CreateServices(apiKey).BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

    public static TheoryData<Type> ScopedServiceTypes => new()
    {
        typeof(TaskFlowDbContext),
        typeof(IUnitOfWork),
        typeof(IUserAccountRepository),
        typeof(IProjectRepository),
        typeof(IWorkItemRepository),
        typeof(INotificationRepository),
        typeof(IDashboardReadRepository),
        typeof(IAuthenticationService),
        typeof(IProjectService),
        typeof(IWorkItemService),
        typeof(IKanbanService),
        typeof(ICalendarService),
        typeof(IDeadlineReminderService),
        typeof(INotificationService),
        typeof(IDashboardService),
        typeof(IAiTaskSuggestionService)
    };

    public static TheoryData<Type> SingletonServiceTypes => new()
    {
        typeof(TimeProvider),
        typeof(IPasswordHasherService),
        typeof(GeminiOptions),
        typeof(ITaskSuggestionProvider),
        typeof(ScopedOperationRunner)
    };

    [Fact]
    public void AddTaskFlow_AllRegistrationsValidateOnBuild()
    {
        // Act
        using var provider = BuildProvider();

        // Assert: ValidateOnBuild tüm bağımlılık zincirlerini doğrular; hata olsaydı istisna fırlatılırdı.
        Assert.NotNull(provider);
    }

    [Theory]
    [MemberData(nameof(ScopedServiceTypes))]
    public void AddTaskFlow_DbContextAndDependentServicesAreScoped(Type serviceType)
    {
        // Arrange
        var services = CreateServices();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        // Act
        object first, sameScope, otherScope;
        using (var scope = provider.CreateScope())
        {
            first = scope.ServiceProvider.GetRequiredService(serviceType);
            sameScope = scope.ServiceProvider.GetRequiredService(serviceType);
        }
        using (var scope = provider.CreateScope())
        {
            otherScope = scope.ServiceProvider.GetRequiredService(serviceType);
        }

        // Assert
        Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, d => d.ServiceType == serviceType).Lifetime);
        Assert.Same(first, sameScope);
        Assert.NotSame(first, otherScope);
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService(serviceType));
    }

    [Theory]
    [MemberData(nameof(SingletonServiceTypes))]
    public void AddTaskFlow_StatelessInfrastructureIsSingleton(Type serviceType)
    {
        // Arrange
        var services = CreateServices();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        // Act
        object fromRoot = provider.GetRequiredService(serviceType);
        object fromScope;
        using (var scope = provider.CreateScope())
        {
            fromScope = scope.ServiceProvider.GetRequiredService(serviceType);
        }

        // Assert
        Assert.Equal(ServiceLifetime.Singleton, Assert.Single(services, d => d.ServiceType == serviceType).Lifetime);
        Assert.Same(fromRoot, fromScope);
    }

    [Fact]
    public void AddTaskFlow_UsesSystemTimeProviderIdentityHasherAndGeminiProvider()
    {
        // Arrange
        using var provider = BuildProvider();

        // Act & Assert
        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
        Assert.IsType<IdentityPasswordHasherService>(provider.GetRequiredService<IPasswordHasherService>());
        Assert.IsType<GeminiTaskSuggestionProvider>(provider.GetRequiredService<ITaskSuggestionProvider>());
    }

    [Fact]
    public void AddTaskFlow_DbContextUsesGivenSqliteDatabase()
    {
        // Arrange
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        // Act
        var context = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();

        // Assert
        Assert.True(context.Database.IsSqlite());
        Assert.Equal(_database.DatabasePath, context.Database.GetDbConnection().DataSource);
    }

    [Fact]
    public async Task AddTaskFlow_WithoutApiKey_AiReturnsNotConfiguredAndOtherModulesWork()
    {
        // Arrange
        using var provider = BuildProvider(apiKey: null);
        Assert.True((await TaskFlowDatabaseInitializer.InitializeAsync(provider)).IsSuccess);
        var operations = provider.GetRequiredService<ScopedOperationRunner>();

        // Act
        var user = await operations.RunAsync<IAuthenticationService, AuthenticationResult>((auth, ct) =>
            auth.RegisterAsync(new RegisterRequest { DisplayName = "Test Kullanıcı", Email = "di@example.com", Password = "uzun-test-parolasi-123" }, ct));
        var ownerId = user.User!.Id;
        var project = await operations.RunAsync<IProjectService, ServiceResult<ProjectDto>>((projects, ct) =>
            projects.CreateProjectAsync(ownerId, new CreateProjectRequest { Name = "DI Projesi" }, ct));
        var suggestions = await operations.RunAsync<IAiTaskSuggestionService, TaskSuggestionResult>((ai, ct) =>
            ai.GenerateSuggestionsAsync(ownerId, new GenerateTaskSuggestionsRequest(project.Value!.Id, "Planla"), ct));

        // Assert
        Assert.Equal(AuthenticationStatus.Success, user.Status);
        Assert.Equal(ServiceResultStatus.Success, project.Status);
        Assert.Equal(TaskSuggestionStatus.NotConfigured, suggestions.Status);
    }

    [Fact]
    public void AddTaskFlow_InvalidArguments_Throw()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act & Assert
        Assert.Throws<ArgumentException>(() => services.AddTaskFlow(" ", new GeminiOptions(null)));
        Assert.Throws<ArgumentNullException>(() => services.AddTaskFlow(_database.ConnectionString(), null!));
    }
}
