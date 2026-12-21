using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace TaskFlow.Infrastructure.Persistence;

/// <summary>
/// Uygulama başlangıcında veritabanı konumunu çözer ve bekleyen migration'ları uygular.
/// Beklenen dosya/SQLite hataları kullanıcıya gösterilebilir sonuçlara dönüştürülür; diğer istisnalar
/// gizlenmez, çağırana iletilir.
/// </summary>
public static class TaskFlowDatabaseInitializer
{
    // https://www.sqlite.org/rescode.html (birincil sonuç kodları)
    private const int SqlitePerm = 3;
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;
    private const int SqliteReadOnly = 8;
    private const int SqliteCorrupt = 11;
    private const int SqliteFull = 13;
    private const int SqliteCantOpen = 14;
    private const int SqliteNotADatabase = 26;

    /// <summary>
    /// Bağlantı dizesini <paramref name="resolveConnectionString"/> ile alır (varsayılan:
    /// <see cref="TaskFlowDatabasePath.GetConnectionString"/>; klasörü de oluşturur).
    /// </summary>
    public static DatabaseInitializationResult TryResolveConnectionString(
        out string? connectionString,
        Func<string>? resolveConnectionString = null)
    {
        resolveConnectionString ??= TaskFlowDatabasePath.GetConnectionString;
        connectionString = null;

        try
        {
            connectionString = resolveConnectionString();
            return DatabaseInitializationResult.Success();
        }
        catch (UnauthorizedAccessException)
        {
            return DatabaseInitializationResult.Failure(DatabaseInitializationStatus.AccessDenied);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or IOException)
        {
            // Geçersiz karakterler, çok uzun yol veya klasör yerine dosya bulunan konum.
            return DatabaseInitializationResult.Failure(DatabaseInitializationStatus.InvalidPath);
        }
    }

    /// <summary>Kendi scope'unda bir DbContext alır ve bekleyen migration'ları uygular.</summary>
    public static async Task<DatabaseInitializationResult> InitializeAsync(
        IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        try
        {
            await using var scope = services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            await context.Database.MigrateAsync(cancellationToken);
            return DatabaseInitializationResult.Success();
        }
        catch (SqliteException exception)
        {
            return DatabaseInitializationResult.Failure(Classify(exception.SqliteErrorCode));
        }
        catch (UnauthorizedAccessException)
        {
            return DatabaseInitializationResult.Failure(DatabaseInitializationStatus.AccessDenied);
        }
    }

    private static DatabaseInitializationStatus Classify(int sqliteErrorCode) => (sqliteErrorCode & 0xFF) switch
    {
        SqliteBusy or SqliteLocked => DatabaseInitializationStatus.Locked,
        SqliteCorrupt or SqliteNotADatabase => DatabaseInitializationStatus.Corrupt,
        SqliteFull => DatabaseInitializationStatus.DiskFull,
        SqlitePerm or SqliteReadOnly or SqliteCantOpen => DatabaseInitializationStatus.AccessDenied,
        _ => DatabaseInitializationStatus.DatabaseError
    };
}
