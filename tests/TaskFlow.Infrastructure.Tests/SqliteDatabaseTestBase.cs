using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Domain.Entities;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.Infrastructure.Tests;

/// <summary>
/// xUnit her test için yeni bir sınıf örneği oluşturur; bu sayede her test kendi
/// bellek içi SQLite bağlantısını ve veritabanını alır. Bağlantı test bitene kadar
/// açık kalır, çünkü bellek içi veritabanı bağlantı kapanınca silinir.
/// Gerçek kullanıcı veritabanı dosyası (TaskFlowDatabasePath) hiç kullanılmaz.
/// </summary>
public abstract class SqliteDatabaseTestBase : IAsyncLifetime
{
    protected SqliteConnection Connection { get; }

    private readonly DbContextOptions<TaskFlowDbContext> _options;

    protected SqliteDatabaseTestBase()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = ":memory:",
            ForeignKeys = true
        }.ToString();

        Connection = new SqliteConnection(connectionString);

        _options = new DbContextOptionsBuilder<TaskFlowDbContext>()
            .UseSqlite(Connection)
            .Options;
    }

    public async Task InitializeAsync()
    {
        await Connection.OpenAsync();

        await using var context = CreateContext();
        await context.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await Connection.DisposeAsync();

    /// <summary>
    /// Aynı veritabanına bağlı, boş change tracker'a sahip yeni bir context oluşturur.
    /// </summary>
    protected TaskFlowDbContext CreateContext() => new(_options);

    /// <summary>
    /// Ortak context paylaşan repository'ler ve Unit of Work içeren yeni bir kapsam oluşturur.
    /// </summary>
    protected Repositories.RepositoryScope CreateScope() => new(CreateContext());

    protected async Task<long> ExecuteScalarAsync(string sql)
    {
        await using var command = Connection.CreateCommand();
        command.CommandText = sql;
        return (long)(await command.ExecuteScalarAsync())!;
    }

    protected async Task<UserAccount> SeedUserAsync(string email = "user@example.com")
    {
        var user = new UserAccount("Test Kullanıcı", email, "hashed-password");
        await using var context = CreateContext();
        context.UserAccounts.Add(user);
        await context.SaveChangesAsync();
        return user;
    }

    protected async Task<(UserAccount User, Project Project, WorkItem WorkItem, Notification Notification)> SeedGraphAsync()
    {
        var user = new UserAccount("Test Kullanıcı", "graph@example.com", "hashed-password");
        var project = new Project(user.Id, "Proje", "Açıklama");
        var workItem = new WorkItem(project.Id, "Görev");
        var notification = new Notification(user.Id, "Başlık", "Mesaj", Domain.Enums.NotificationType.DueSoon, workItem.Id);

        await using var context = CreateContext();
        context.AddRange(user, project, workItem, notification);
        await context.SaveChangesAsync();

        return (user, project, workItem, notification);
    }
}
