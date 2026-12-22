using EvalDiff.Domain.Common;

namespace EvalDiff.Application.Evaluations;

public interface IRunDispatcher
{
    Task<Result<EvalRunDto>> DispatchAsync(
        TriggerEvalRunCommand command,
        CancellationToken cancellationToken = default);
}
