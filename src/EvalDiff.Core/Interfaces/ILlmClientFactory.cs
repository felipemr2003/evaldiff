using EvalDiff.Core.Common;

namespace EvalDiff.Core.Interfaces;

public interface ILlmClientFactory
{
    Result<ILlmClient> Resolve(string modelName);
}
