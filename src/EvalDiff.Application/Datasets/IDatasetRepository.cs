using EvalDiff.Domain.Datasets;

namespace EvalDiff.Application.Datasets;

public interface IDatasetRepository
{
    Task<Dataset?> GetByIdWithCasesAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TestCase?> GetTestCaseByIdAsync(Guid testCaseId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Dataset>> ListAsync(CancellationToken cancellationToken = default);
    Task AddAsync(Dataset dataset, CancellationToken cancellationToken = default);
}
