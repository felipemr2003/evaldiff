using EvalDiff.Core.Common;
using EvalDiff.Core.Entities;
using EvalDiff.Core.Interfaces;
using EvalDiff.Core.Services;
using EvalDiff.Infra.Llm;
using Microsoft.Extensions.Options;

namespace EvalDiff.Infra.Dispatch;

/// <summary>
/// V1 in-memory dispatcher using SemaphoreSlim concurrency control.
/// Designed to be swapped for a queue/worker dispatcher in V3 via DI.
/// </summary>
public sealed class InMemoryRunDispatcher(
    EvaluationEngineService engine,
    IOptions<EvalEngineOptions> options) : IRunDispatcher
{
    public Task<Result<EvalRun>> DispatchAsync(
        Guid datasetId,
        string modelName,
        string promptVersion,
        string systemPrompt,
        CancellationToken cancellationToken = default) =>
        engine.ExecuteRunAsync(
            datasetId,
            modelName,
            promptVersion,
            systemPrompt,
            options.Value.MaxConcurrency,
            cancellationToken);
}
