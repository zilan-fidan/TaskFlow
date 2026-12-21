using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Domain.Entities;

namespace TaskFlow.Infrastructure.Persistence.Repositories;

public sealed class UserAccountRepository : IUserAccountRepository
{
    private readonly TaskFlowDbContext _context;

    public UserAccountRepository(TaskFlowDbContext context)
    {
        _context = context;
    }

    public Task<UserAccount?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        _context.UserAccounts
            .SingleOrDefaultAsync(user => user.Id == userId, cancellationToken);

    public Task<UserAccount?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        _context.UserAccounts
            .SingleOrDefaultAsync(user => user.Email == normalizedEmail, cancellationToken);

    public async Task AddAsync(UserAccount userAccount, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userAccount);
        await _context.UserAccounts.AddAsync(userAccount, cancellationToken);
    }
}
