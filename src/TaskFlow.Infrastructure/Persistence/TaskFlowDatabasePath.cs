using Microsoft.Data.Sqlite;

namespace TaskFlow.Infrastructure.Persistence;

/// <summary>
/// SQLite veritabanı dosyasının konumunu platformdan bağımsız olarak belirler.
/// Varsayılan konum: LocalApplicationData/TaskFlow/taskflow.db
/// (macOS: ~/Library/Application Support, Windows: %LOCALAPPDATA%).
/// TASKFLOW_DB_PATH ortam değişkeni verilirse o yol kullanılır.
/// </summary>
public static class TaskFlowDatabasePath
{
    public const string EnvironmentVariableName = "TASKFLOW_DB_PATH";
    public const string ApplicationFolderName = "TaskFlow";
    public const string DatabaseFileName = "taskflow.db";

    public static string GetDatabasePath()
    {
        var overridePath = Environment.GetEnvironmentVariable(EnvironmentVariableName);

        var databasePath = string.IsNullOrWhiteSpace(overridePath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                ApplicationFolderName,
                DatabaseFileName)
            : Path.GetFullPath(overridePath.Trim());

        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        return databasePath;
    }

    public static string GetConnectionString() =>
        new SqliteConnectionStringBuilder { DataSource = GetDatabasePath() }.ToString();
}
