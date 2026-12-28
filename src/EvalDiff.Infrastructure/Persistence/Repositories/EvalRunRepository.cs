using EvalDiff.Application.Evaluations;
using EvalDiff.Domain.Evaluations;
using Microsoft.EntityFrameworkCore;

namespace EvalDiff.Infrastructure.Persistence.Repositories;

public sealed class EvalRunRepository(AppDbContext dbContext) : IEvalRunRepository
{
    public Task<EvalRun?> GetByIdWithResultsAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.EvalRuns
            .AsNoTracking()
            .Include(r => r.Results)
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<EvalRun?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.EvalRuns
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<EvalCaseResult?> GetCaseResultByIdAsync(Guid caseResultId, CancellationToken cancellationToken = default) =>
        dbContext.EvalCaseResults
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == caseResultId, cancellationToken);

    public async Task<IReadOnlyList<EvalRun>> ListByDatasetAsync(Guid datasetId, CancellationToken cancellationToken = default) =>
        await dbContext.EvalRuns
            .AsNoTracking()
            .Where(r => r.DatasetId == datasetId)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(EvalRun evalRun, CancellationToken cancellationToken = default) =>
        await dbContext.EvalRuns.AddAsync(evalRun, cancellationToken);

    public async Task AddCaseResultsAsync(IEnumerable<EvalCaseResult> results, CancellationToken cancellationToken = default) =>
        await dbContext.EvalCaseResults.AddRangeAsync(results, cancellationToken);

    public async Task<bool> TryTransitionStatusAsync(
        Guid id,
        EvalRunStatus expectedStatus,
        EvalRunStatus newStatus,
        string? failureReason = null,
        DateTimeOffset? completedAt = null,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var truncatedReason = failureReason is null
            ? null
            : (failureReason.Length > 500 ? failureReason[..500] : failureReason);

        var updated = await dbContext.EvalRuns
            .Where(r => r.Id == id && r.Status == expectedStatus)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(r => r.Status, newStatus)
                    .SetProperty(r => r.FailureReason, truncatedReason)
                    .SetProperty(r => r.CompletedAt, completedAt)
                    .SetProperty(r => r.UpdatedAt, now),
                cancellationToken);

        return updated > 0;
    }

    public async Task<int> MarkOrphanedRunsAsFailedAsync(
        bool includePending,
        DateTimeOffset createdBeforeUtc,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var truncatedReason = reason.Length > 500 ? reason[..500] : reason;

        var query = includePending
            ? dbContext.EvalRuns.Where(r =>
                r.CreatedAt < createdBeforeUtc &&
                (r.Status == EvalRunStatus.Running || r.Status == EvalRunStatus.Pending))
            : dbContext.EvalRuns.Where(r =>
                r.CreatedAt < createdBeforeUtc &&
                r.Status == EvalRunStatus.Running);

        return await query.ExecuteUpdateAsync(
            setters => setters
                .SetProperty(r => r.Status, EvalRunStatus.Failed)
                .SetProperty(r => r.FailureReason, truncatedReason)
                .SetProperty(r => r.CompletedAt, now)
                .SetProperty(r => r.UpdatedAt, now),
            cancellationToken);
    }
}
