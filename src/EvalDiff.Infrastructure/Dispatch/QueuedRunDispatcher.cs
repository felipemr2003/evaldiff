using EvalDiff.Application.Evaluations;
using EvalDiff.Domain.Common;

namespace EvalDiff.Infrastructure.Dispatch;

/// <summary>
/// Asynchronous IRunDispatcher implementation that persists Pending runs and enqueues them onto IEvalJobQueue.
/// Active on POST /api/v1/runs when EvalEngine:ExecutionMode is set to Async.
/// </summary>
public sealed class QueuedRunDispatcher(IEvaluationService evaluationService) : IRunDispatcher
{
    public Task<Result<EvalRunDto>> DispatchAsync(
        TriggerEvalRunCommand command,
        CancellationToken cancellationToken = default) =>
        evaluationService.EnqueueRunAsync(command, cancellationToken);
}
