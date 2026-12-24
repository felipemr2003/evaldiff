using EvalDiff.Domain.Common;

namespace EvalDiff.Application.Evaluations;

public interface IRunComparisonService
{
    Task<Result<RunComparisonDto>> CompareRunsAsync(
        Guid baselineRunId,
        Guid candidateRunId,
        ReleaseGatePolicy? policy = null,
        CancellationToken cancellationToken = default);
}
