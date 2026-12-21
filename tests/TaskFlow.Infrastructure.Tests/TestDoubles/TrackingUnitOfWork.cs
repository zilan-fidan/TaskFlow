using TaskFlow.Application.Interfaces.Persistence;

namespace TaskFlow.Infrastructure.Tests.TestDoubles;

/// <summary>Gerçek Unit of Work'ü sarar; SaveChangesAsync çağrılarını sayar veya verilen hatayı fırlatır.</summary>
public sealed class TrackingUnitOfWork(IUnitOfWork inner) : IUnitOfWork
{
    public int SaveCount { get; private set; }
    public Exception? FailWith { get; init; }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveCount++;
        return FailWith is null ? inner.SaveChangesAsync(cancellationToken) : throw FailWith;
    }
}
