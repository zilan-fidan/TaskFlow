using Microsoft.Extensions.DependencyInjection;

namespace TaskFlow.Infrastructure.DependencyInjection;

/// <summary>
/// Her kullanıcı işlemini yeni bir DI scope'unda çalıştırır: işlem kendi DbContext'ini alır ve scope işlem
/// bitince (hata olsa bile) kapatılır. Böylece başarısız bir kayıttan kalan izlenen değişiklikler sonraki
/// işlemlere taşınmaz ve formlar uzun ömürlü DbContext tutmaz.
/// </summary>
public sealed class ScopedOperationRunner
{
    private readonly IServiceScopeFactory _scopeFactory;

    public ScopedOperationRunner(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task<TResult> RunAsync<TService, TResult>(
        Func<TService, CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default)
        where TService : notnull
    {
        ArgumentNullException.ThrowIfNull(operation);
        cancellationToken.ThrowIfCancellationRequested();

        await using var scope = _scopeFactory.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<TService>();
        return await operation(service, cancellationToken);
    }

    public async Task RunAsync<TService>(
        Func<TService, CancellationToken, Task> operation,
        CancellationToken cancellationToken = default)
        where TService : notnull
    {
        ArgumentNullException.ThrowIfNull(operation);
        cancellationToken.ThrowIfCancellationRequested();

        await using var scope = _scopeFactory.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<TService>();
        await operation(service, cancellationToken);
    }
}
