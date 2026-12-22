using EvalDiff.Core.Models;

namespace EvalDiff.Core.Interfaces;

public interface ILlmClient
{
    string ProviderName { get; }
    bool SupportsModel(string modelName);
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default);
}
