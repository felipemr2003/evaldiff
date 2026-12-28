using EvalDiff.Domain.Evaluations;

namespace EvalDiff.Application.Evaluations;

public interface IEvalRunRepository
{
    Task<EvalRun?> GetByIdWithResultsAsync(Guid id, CancellationToken cancellationToken = default);
    Task<EvalRun?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken = default);
    Task<EvalCaseResult?> GetCaseResultByIdAsync(Guid caseResultId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<EvalRun>> ListByDatasetAsync(Guid datasetId, CancellationToken cancellationToken = default);
    Task AddAsync(EvalRun evalRun, CancellationToken cancellationToken = default);
    Task AddCaseResultsAsync(IEnumerable<EvalCaseResult> results, CancellationToken cancellationToken = default);
    Task<bool> TryTransitionStatusAsync(
        Guid id,
        EvalRunStatus expectedStatus,
        EvalRunStatus newStatus,
        string? failureReason = null,
        DateTimeOffset? completedAt = null,
        CancellationToken cancellationToken = default);
    Task<int> MarkOrphanedRunsAsFailedAsync(
        bool includePending,
        DateTimeOffset createdBeforeUtc,
        string reason,
        CancellationToken cancellationToken = default);
}
