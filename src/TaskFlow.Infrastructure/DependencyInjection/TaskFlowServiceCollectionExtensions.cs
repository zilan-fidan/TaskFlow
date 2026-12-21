using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.Application.Interfaces.AI;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Application.Interfaces.Security;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Application.Services;
using TaskFlow.Infrastructure.AI;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Persistence.Repositories;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.Infrastructure.DependencyInjection;

/// <summary>
/// Platformdan bağımsız DI kayıtları; masaüstü veya başka bir istemci aynı kayıtları kullanır.
/// <list type="bullet">
/// <item>Scoped: DbContext, repository'ler, Unit of Work ve tüm Application servisleri. Her kullanıcı işlemi
/// kendi scope'unda çalışmalıdır (<see cref="ScopedOperationRunner"/>).</item>
/// <item>Singleton: durumsuz altyapı (TimeProvider, parola hashleme, Gemini ayarları ve sağlayıcısı).</item>
/// </list>
/// </summary>
public static class TaskFlowServiceCollectionExtensions
{
    public static IServiceCollection AddTaskFlow(
        this IServiceCollection services,
        string connectionString,
        GeminiOptions geminiOptions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(geminiOptions);

        // Persistence (scoped)
        services.AddDbContext<TaskFlowDbContext>(
            options => options.UseSqlite(connectionString),
            contextLifetime: ServiceLifetime.Scoped,
            optionsLifetime: ServiceLifetime.Singleton);
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddScoped<IUserAccountRepository, UserAccountRepository>();
        services.AddScoped<IProjectRepository, ProjectRepository>();
        services.AddScoped<IWorkItemRepository, WorkItemRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<IDashboardReadRepository, DashboardReadRepository>();

        // Application servisleri (scoped: DbContext'e bağımlılar)
        services.AddScoped<IAuthenticationService, AuthenticationService>();
        services.AddScoped<IProjectService, ProjectService>();
        services.AddScoped<IWorkItemService, WorkItemService>();
        services.AddScoped<IKanbanService, KanbanService>();
        services.AddScoped<ICalendarService, CalendarService>();
        services.AddScoped<IDeadlineReminderService, DeadlineReminderService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<IAiTaskSuggestionService, AiTaskSuggestionService>();

        // Durumsuz altyapı (singleton)
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IPasswordHasherService, IdentityPasswordHasherService>();

        // API anahtarı yoksa sağlayıcı yine oluşturulur ve istek atmadan NotConfigured döner;
        // böylece diğer modüller etkilenmez. HttpClient uygulama ömrü boyunca tek örnektir ve
        // bağlantılar DNS değişikliklerini izlemek için periyodik olarak yenilenir.
        services.AddSingleton(geminiOptions);
        services.AddSingleton<ITaskSuggestionProvider>(provider => new GeminiTaskSuggestionProvider(
            new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }),
            provider.GetRequiredService<GeminiOptions>()));

        services.AddSingleton<ScopedOperationRunner>();
        return services;
    }
}
