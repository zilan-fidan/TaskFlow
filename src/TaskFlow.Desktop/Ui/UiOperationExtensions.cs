using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop.Ui;

/// <summary>
/// Servis çağrılarını UI iş parçacığından alır. SQLite sağlayıcısı ve parola hashleme işlemleri fiilen eşzamanlı
/// çalıştığından, doğrudan await edildiklerinde arayüzü dondurabilirler. Her çağrı yine kendi DI scope'unda,
/// tek bir arka plan görevi içinde çalışır; sonuç UI senkronizasyon bağlamına geri döner.
/// </summary>
internal static class UiOperationExtensions
{
    public static Task<TResult> RunInBackgroundAsync<TService, TResult>(
        this ScopedOperationRunner operations,
        Func<TService, CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken)
        where TService : notnull =>
        Task.Run(() => operations.RunAsync(operation, cancellationToken), cancellationToken);
}
