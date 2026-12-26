using EvalDiff.Domain.Evaluations;

namespace EvalDiff.Application.Evaluations;

public interface IEvalRunRepository
{
    Task<EvalRun?> GetByIdWithResultsAsync(Guid id, CancellationToken cancellationToken = default);
    Task<EvalCaseResult?> GetCaseResultByIdAsync(Guid caseResultId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<EvalRun>> ListByDatasetAsync(Guid datasetId, CancellationToken cancellationToken = default);
    Task AddAsync(EvalRun evalRun, CancellationToken cancellationToken = default);
}
