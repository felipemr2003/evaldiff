using EvalDiff.Core.Common;
using EvalDiff.Core.Entities;

namespace EvalDiff.Core.Interfaces;

public interface IRunDispatcher
{
    Task<Result<EvalRun>> DispatchAsync(
        Guid datasetId,
        string modelName,
        string promptVersion,
        string systemPrompt,
        CancellationToken cancellationToken = default);
}
