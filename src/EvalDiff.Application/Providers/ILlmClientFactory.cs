using EvalDiff.Domain.Common;

namespace EvalDiff.Application.Providers;

public interface ILlmClientFactory
{
    Result<ILlmClient> Resolve(string modelName);
    IReadOnlyList<ProviderDescriptor> ListProviders();
}
