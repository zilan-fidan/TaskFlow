using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.Infrastructure.AI;
using TaskFlow.Infrastructure.DependencyInjection;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.Infrastructure.Tests;

public sealed class TaskFlowDatabaseInitializerTests : IDisposable
{
    private readonly TemporaryDatabaseDirectory _database = new();

    public void Dispose() => _database.Dispose();

    private ServiceProvider BuildProvider(int? defaultTimeoutSeconds = null) =>
        new ServiceCollection()
            .AddTaskFlow(_database.ConnectionString(defaultTimeoutSeconds), new GeminiOptions(null))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

    [Fact]
    public async Task InitializeAsync_NewDatabase_AppliesAllMigrationsAndIsIdempotent()
    {
        // Arrange
        using var provider = BuildProvider();

        // Act
        var first = await TaskFlowDatabaseInitializer.InitializeAsync(provider);
        var second = await TaskFlowDatabaseInitializer.InitializeAsync(provider);

        // Assert
        Assert.True(first.IsSuccess);
        Assert.Null(first.ErrorMessage);
        Assert.True(second.IsSuccess);
        Assert.True(File.Exists(_database.DatabasePath));

        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.Equal(context.Database.GetMigrations(), await context.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task InitializeAsync_FileIsNotADatabase_ReturnsCorruptWithSafeMessage()
    {
        // Arrange
        await File.WriteAllTextAsync(_database.DatabasePath, new string('x', 4096));
        using var provider = BuildProvider();

        // Act
        var result = await TaskFlowDatabaseInitializer.InitializeAsync(provider);

        // Assert
        Assert.Equal(DatabaseInitializationStatus.Corrupt, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.DoesNotContain("SQLite Error", result.ErrorMessage);
        Assert.DoesNotContain("file is not a database", result.ErrorMessage);
    }

    [Fact]
    public async Task InitializeAsync_DatabaseLockedByAnotherConnection_ReturnsLocked()
    {
        // Arrange
        await using var locker = new SqliteConnection(_database.ConnectionString());
        await locker.OpenAsync();
        await using (var command = locker.CreateCommand())
        {
            command.CommandText = "BEGIN EXCLUSIVE;";
            await command.ExecuteNonQueryAsync();
        }

        using var provider = BuildProvider(defaultTimeoutSeconds: 1);

        // Act
        var result = await TaskFlowDatabaseInitializer.InitializeAsync(provider);

        // Assert
        Assert.Equal(DatabaseInitializationStatus.Locked, result.Status);
        Assert.Contains("başka bir işlem", result.ErrorMessage);
    }

    [Fact]
    public async Task InitializeAsync_DirectoryMissing_ReturnsAccessDenied()
    {
        // Arrange: SQLite klasör oluşturmaz; dosya açılamaz (SQLITE_CANTOPEN).
        var missing = Path.Combine(_database.DirectoryPath, "yok", "taskflow.db");
        using var provider = new ServiceCollection()
            .AddTaskFlow(new SqliteConnectionStringBuilder { DataSource = missing, Pooling = false }.ToString(), new GeminiOptions(null))
            .BuildServiceProvider();

        // Act
        var result = await TaskFlowDatabaseInitializer.InitializeAsync(provider);

        // Assert
        Assert.Equal(DatabaseInitializationStatus.AccessDenied, result.Status);
    }

    [Fact]
    public async Task InitializeAsync_WithCanceledToken_Throws()
    {
        // Arrange
        using var provider = BuildProvider();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => TaskFlowDatabaseInitializer.InitializeAsync(provider, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void TryResolveConnectionString_Success_ReturnsConnectionString()
    {
        // Act
        var result = TaskFlowDatabaseInitializer.TryResolveConnectionString(
            out var connectionString, () => _database.ConnectionString());

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(_database.ConnectionString(), connectionString);
    }

    public static TheoryData<Exception, DatabaseInitializationStatus> ResolutionFailures => new()
    {
        { new UnauthorizedAccessException("erişim yok: /gizli/yol"), DatabaseInitializationStatus.AccessDenied },
        { new IOException("dosya var: /gizli/yol"), DatabaseInitializationStatus.InvalidPath },
        { new PathTooLongException(), DatabaseInitializationStatus.InvalidPath },
        { new ArgumentException("geçersiz karakter"), DatabaseInitializationStatus.InvalidPath },
        { new NotSupportedException(), DatabaseInitializationStatus.InvalidPath }
    };

    [Theory]
    [MemberData(nameof(ResolutionFailures))]
    public void TryResolveConnectionString_PathFailure_ReturnsSafeResult(Exception exception, DatabaseInitializationStatus expected)
    {
        // Act
        var result = TaskFlowDatabaseInitializer.TryResolveConnectionString(out var connectionString, () => throw exception);

        // Assert
        Assert.Equal(expected, result.Status);
        Assert.Null(connectionString);
        Assert.DoesNotContain("/gizli/yol", result.ErrorMessage);
        Assert.Contains("TASKFLOW_DB_PATH", result.ErrorMessage);
    }

    [Fact]
    public void TryResolveConnectionString_PathUnderExistingFile_ReturnsInvalidPath()
    {
        // Arrange: klasör olması gereken yerde bir dosya var; Directory.CreateDirectory IOException fırlatır.
        var blocker = Path.Combine(_database.DirectoryPath, "dosya");
        File.WriteAllText(blocker, "engel");

        // Act
        var result = TaskFlowDatabaseInitializer.TryResolveConnectionString(
            out _, () => { Directory.CreateDirectory(Path.Combine(blocker, "alt")); return "unused"; });

        // Assert
        Assert.Equal(DatabaseInitializationStatus.InvalidPath, result.Status);
    }

    [Fact]
    public void TryResolveConnectionString_UnexpectedException_IsNotHidden()
    {
        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => TaskFlowDatabaseInitializer.TryResolveConnectionString(
            out _, () => throw new InvalidOperationException()));
    }

    [Fact]
    public void Failure_WithSuccessStatus_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => DatabaseInitializationResult.Failure(DatabaseInitializationStatus.Success));
    }
}
