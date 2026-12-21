using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using TaskFlow.Application.Exceptions;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Domain.Entities;
using TaskFlow.Infrastructure.Persistence.Configurations;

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
        catch (DbUpdateException exception) when (IsDuplicateDeadlineReminderViolation(exception))
        {
            throw new DuplicateDeadlineReminderException(exception);
        }
    }

    /// <summary>Yalnızca UserAccounts.Email unique index ihlalini tanır.</summary>
    private bool IsDuplicateEmailViolation(DbUpdateException exception) =>
        IsUniqueViolation(
            exception,
            _context.Model.FindEntityType(typeof(UserAccount))?.FindProperty(nameof(UserAccount.Email)) is { } email
                ? [email]
                : null);

    /// <summary>Yalnızca otomatik teslim tarihi bildirimlerinin birleşik unique index ihlalini tanır.</summary>
    private bool IsDuplicateDeadlineReminderViolation(DbUpdateException exception) =>
        IsUniqueViolation(
            exception,
            _context.Model.FindEntityType(typeof(Notification))?
                .GetIndexes()
                .SingleOrDefault(index => index.GetDatabaseName() == NotificationConfiguration.DeadlineReminderIndexName)?
                .Properties);

    /// <summary>
    /// SQLite unique ihlallerini "UNIQUE constraint failed: &lt;tablo&gt;.&lt;sütun&gt;, ..." mesajıyla bildirir.
    /// Tablo ve sütun adları sabit yazılmak yerine EF modelinden okunur; yalnızca tam sütun listesi
    /// eşleşirse ihlal tanınır. Diğer tüm hatalar olduğu gibi iletilir.
    /// </summary>
    private static bool IsUniqueViolation(DbUpdateException exception, IReadOnlyList<IReadOnlyProperty>? properties)
    {
        if (properties is null || properties.Count == 0
            || exception.InnerException is not SqliteException
            {
                SqliteExtendedErrorCode: SqliteUniqueConstraintErrorCode
            } sqliteException)
        {
            return false;
        }

        var tableName = properties[0].DeclaringType.GetTableName();
        if (tableName is null)
        {
            return false;
        }

        var columns = properties.Select(property => $"{tableName}.{property.GetColumnName()}");
        var expected = $"UNIQUE constraint failed: {string.Join(", ", columns)}";

        return sqliteException.Message.EndsWith(expected, StringComparison.Ordinal)
            || sqliteException.Message.Contains(expected + "'", StringComparison.Ordinal);
    }
}
