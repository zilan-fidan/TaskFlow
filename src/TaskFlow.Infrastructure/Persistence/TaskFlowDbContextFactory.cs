using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace TaskFlow.Infrastructure.Persistence;

/// <summary>
/// dotnet ef araçlarının tasarım zamanında DbContext oluşturması için kullanılır.
/// </summary>
public sealed class TaskFlowDbContextFactory : IDesignTimeDbContextFactory<TaskFlowDbContext>
{
    public TaskFlowDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<TaskFlowDbContext>()
            .UseSqlite(TaskFlowDatabasePath.GetConnectionString())
            .Options;

        return new TaskFlowDbContext(options);
    }
}
