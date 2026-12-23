using EvalDiff.Domain.Common;

namespace EvalDiff.Application.Evaluations;

public interface IEvaluationService
{
    Task<Result<EvalRunDto>> ExecuteRunAsync(
        TriggerEvalRunCommand command,
        int maxConcurrency = 5,
        CancellationToken cancellationToken = default);

    Task<Result<EvalRunDto>> GetRunByIdAsync(
        Guid runId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EvalRunSummaryDto>> ListByDatasetAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default);
}
