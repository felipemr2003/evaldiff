using EvalDiff.Application.Security;
using EvalDiff.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace EvalDiff.Infrastructure.Persistence.Repositories;

public sealed class RedTeamRunRepository(AppDbContext dbContext) : IRedTeamRunRepository
{
    public async Task AddAsync(RedTeamRun run, CancellationToken cancellationToken = default) =>
        await dbContext.RedTeamRuns.AddAsync(run, cancellationToken);

    public Task<RedTeamRun?> GetByIdWithAttemptsAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.RedTeamRuns
            .AsNoTracking()
            .Include(r => r.Attempts)
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<RedTeamAttempt?> GetAttemptByIdAsync(Guid attemptId, CancellationToken cancellationToken = default) =>
        dbContext.RedTeamAttempts
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attemptId, cancellationToken);

    public async Task<(IReadOnlyList<RedTeamRun> Items, int TotalCount)> ListPagedAsync(
        int limit,
        int offset,
        string? modelName = null,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.RedTeamRuns.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(modelName))
        {
            query = query.Where(r => r.ModelName == modelName);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Skip(offset)
            .Take(limit)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }
}
