using TaskFlow.Application.Interfaces.Persistence;

namespace TaskFlow.Infrastructure.Persistence;

/// <summary>
/// Repository'lerle aynı <see cref="TaskFlowDbContext"/> örneğini paylaşır ve
/// bekleyen tüm değişiklikleri tek bir SaveChanges çağrısıyla kaydeder.
/// Context'in yaşam süresi DI kapsamına aittir; bu sınıf onu dispose etmez.
/// </summary>
public sealed class EfUnitOfWork : IUnitOfWork
{
    private readonly TaskFlowDbContext _context;

    public EfUnitOfWork(TaskFlowDbContext context)
    {
        _context = context;
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        _context.SaveChangesAsync(cancellationToken);
}
