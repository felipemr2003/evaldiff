using EvalDiff.Core.Entities;

namespace EvalDiff.Core.Interfaces;

public interface IEvalRunRepository
{
    Task<EvalRun?> GetByIdWithResultsAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<EvalRun>> ListByDatasetAsync(Guid datasetId, CancellationToken cancellationToken = default);
    Task AddAsync(EvalRun evalRun, CancellationToken cancellationToken = default);
}
