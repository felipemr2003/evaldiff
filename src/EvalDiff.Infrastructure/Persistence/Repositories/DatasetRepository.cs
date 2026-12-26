using EvalDiff.Application.Datasets;
using EvalDiff.Domain.Datasets;
using Microsoft.EntityFrameworkCore;

namespace EvalDiff.Infrastructure.Persistence.Repositories;

public sealed class DatasetRepository(AppDbContext dbContext) : IDatasetRepository
{
    public Task<Dataset?> GetByIdWithCasesAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Datasets
            .Include(d => d.TestCases)
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public Task<TestCase?> GetTestCaseByIdAsync(Guid testCaseId, CancellationToken cancellationToken = default) =>
        dbContext.TestCases
            .AsNoTracking()
            .FirstOrDefaultAsync(tc => tc.Id == testCaseId, cancellationToken);

    public async Task<IReadOnlyList<Dataset>> ListAsync(CancellationToken cancellationToken = default) =>
        await dbContext.Datasets
            .AsNoTracking()
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(Dataset dataset, CancellationToken cancellationToken = default) =>
        await dbContext.Datasets.AddAsync(dataset, cancellationToken);
}
