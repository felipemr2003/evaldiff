namespace EvalDiff.Application.Providers;

public interface ILlmClient
{
    string ProviderName { get; }
    bool SupportsModel(string modelName);
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default);
}
