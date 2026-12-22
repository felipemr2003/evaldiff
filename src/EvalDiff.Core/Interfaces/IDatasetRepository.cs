using EvalDiff.Core.Entities;

namespace EvalDiff.Core.Interfaces;

public interface IDatasetRepository
{
    Task<Dataset?> GetByIdWithCasesAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Dataset>> ListAsync(CancellationToken cancellationToken = default);
    Task AddAsync(Dataset dataset, CancellationToken cancellationToken = default);
}
