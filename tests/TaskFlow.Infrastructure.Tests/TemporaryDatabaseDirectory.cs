using Microsoft.Data.Sqlite;

namespace TaskFlow.Infrastructure.Tests;

/// <summary>
/// Test başına geçici klasör; gerçek kullanıcı veritabanına dokunulmaz. Havuzlama kapalı olduğundan
/// dosya tanıtıcıları açık kalmaz ve klasör test sonunda silinir.
/// </summary>
public sealed class TemporaryDatabaseDirectory : IDisposable
{
    public TemporaryDatabaseDirectory()
    {
        DirectoryPath = Path.Combine(Path.GetTempPath(), "taskflow-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DirectoryPath);
    }

    public string DirectoryPath { get; }
    public string DatabasePath => Path.Combine(DirectoryPath, "taskflow-test.db");

    public string ConnectionString(int? defaultTimeoutSeconds = null)
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false };
        if (defaultTimeoutSeconds is { } timeout)
        {
            builder.DefaultTimeout = timeout;
        }

        return builder.ToString();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(DirectoryPath, recursive: true);
        }
        catch (IOException)
        {
            // Geçici klasör; silinemezse işletim sistemi temizler.
        }
    }
}
