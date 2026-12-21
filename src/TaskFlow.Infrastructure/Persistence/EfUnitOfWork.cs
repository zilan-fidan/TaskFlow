using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Exceptions;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Domain.Entities;

namespace TaskFlow.Infrastructure.Persistence;

/// <summary>
/// Repository'lerle aynı <see cref="TaskFlowDbContext"/> örneğini paylaşır ve
/// bekleyen tüm değişiklikleri tek bir SaveChanges çağrısıyla kaydeder.
/// Context'in yaşam süresi DI kapsamına aittir; bu sınıf onu dispose etmez.
/// Kaydetme başarısız olursa bekleyen değişiklikler context'te kalır; kapsam yeniden kullanılmamalıdır.
/// </summary>
public sealed class EfUnitOfWork : IUnitOfWork
{
    // SQLITE_CONSTRAINT_UNIQUE
    private const int SqliteUniqueConstraintErrorCode = 2067;

    private readonly TaskFlowDbContext _context;

    public EfUnitOfWork(TaskFlowDbContext context)
    {
        _context = context;
    }

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsDuplicateEmailViolation(exception))
        {
            throw new DuplicateEmailException(exception);
        }
    }

    /// <summary>
    /// Yalnızca UserAccounts.Email unique index ihlalini tanır. SQLite bu hatayı
    /// "UNIQUE constraint failed: &lt;tablo&gt;.&lt;sütun&gt;" mesajıyla bildirir; tablo ve sütun
    /// adları sabit yazılmak yerine EF modelinden okunur. Diğer tüm hatalar olduğu gibi iletilir.
    /// </summary>
    private bool IsDuplicateEmailViolation(DbUpdateException exception)
    {
        if (exception.InnerException is not SqliteException
            {
                SqliteExtendedErrorCode: SqliteUniqueConstraintErrorCode
            } sqliteException)
        {
            return false;
        }

        var entityType = _context.Model.FindEntityType(typeof(UserAccount));
        var tableName = entityType?.GetTableName();
        var columnName = entityType?.FindProperty(nameof(UserAccount.Email))?.GetColumnName();

        if (tableName is null || columnName is null)
        {
            return false;
        }

        return sqliteException.Message.Contains(
            $"UNIQUE constraint failed: {tableName}.{columnName}",
            StringComparison.Ordinal);
    }
}
