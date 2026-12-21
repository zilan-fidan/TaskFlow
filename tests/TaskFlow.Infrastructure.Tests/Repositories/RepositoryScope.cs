using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Persistence.Repositories;

namespace TaskFlow.Infrastructure.Tests.Repositories;

/// <summary>
/// Uygulamadaki tek bir DI kapsamını taklit eder: tüm repository'ler ve Unit of Work
/// aynı DbContext örneğini paylaşır. Context'i yalnızca bu kapsam dispose eder.
/// </summary>
public sealed class RepositoryScope : IAsyncDisposable
{
    public RepositoryScope(TaskFlowDbContext context)
    {
        Context = context;
        Users = new UserAccountRepository(context);
        Projects = new ProjectRepository(context);
        WorkItems = new WorkItemRepository(context);
        Notifications = new NotificationRepository(context);
        UnitOfWork = new EfUnitOfWork(context);
    }

    public TaskFlowDbContext Context { get; }
    public UserAccountRepository Users { get; }
    public ProjectRepository Projects { get; }
    public WorkItemRepository WorkItems { get; }
    public NotificationRepository Notifications { get; }
    public EfUnitOfWork UnitOfWork { get; }

    public ValueTask DisposeAsync() => Context.DisposeAsync();
}
