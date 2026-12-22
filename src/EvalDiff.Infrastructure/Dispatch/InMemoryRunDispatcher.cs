using EvalDiff.Application.Evaluations;
using EvalDiff.Domain.Common;
using EvalDiff.Infrastructure.Providers;
using Microsoft.Extensions.Options;

namespace EvalDiff.Infrastructure.Dispatch;

/// <summary>
/// V1 in-memory dispatcher using SemaphoreSlim concurrency control.
/// Designed to be swapped for a queue/worker dispatcher in V3 via DI.
/// </summary>
public sealed class InMemoryRunDispatcher(
    IEvaluationService evaluationService,
    IOptions<EvalEngineOptions> options) : IRunDispatcher
{
    public Task<Result<EvalRunDto>> DispatchAsync(
        TriggerEvalRunCommand command,
        CancellationToken cancellationToken = default) =>
        evaluationService.ExecuteRunAsync(
            command,
            options.Value.MaxConcurrency,
            cancellationToken);
}
