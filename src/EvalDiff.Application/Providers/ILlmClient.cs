namespace EvalDiff.Application.Providers;

public interface ILlmClient
{
    string ProviderName { get; }
    bool IsConfigured => true;
    bool SupportsModel(string modelName);
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default);
    ProviderDescriptor GetDescriptor() => new(
        Id: ProviderName.ToLowerInvariant(),
        Name: ProviderName,
        IsConfigured: IsConfigured,
        AuthMode: "none",
        Models: []);
}
