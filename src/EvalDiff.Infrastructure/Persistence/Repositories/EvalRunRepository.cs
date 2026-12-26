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
}
