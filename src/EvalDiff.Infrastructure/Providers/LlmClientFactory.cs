using EvalDiff.Application.Providers;
using EvalDiff.Domain.Common;

namespace EvalDiff.Infrastructure.Providers;

public sealed class LlmClientFactory(IEnumerable<ILlmClient> clients) : ILlmClientFactory
{
    private readonly IReadOnlyList<ILlmClient> _clients = clients.ToList();

    public Result<ILlmClient> Resolve(string modelName)
    {
        var trimmed = modelName?.Trim() ?? string.Empty;
        var client = _clients.FirstOrDefault(c => c.SupportsModel(trimmed));
        if (client is null)
        {
            return Result.Failure<ILlmClient>(
                Error.Validation("LlmClient.UnsupportedModel", $"No LLM provider registered for model '{trimmed}'."));
        }

        if (!client.IsConfigured)
        {
            return Result.Failure<ILlmClient>(
                Error.Validation(
                    "LlmClient.ProviderNotConfigured",
                    $"Provider '{client.ProviderName}' is not configured for model '{trimmed}'. Configure its credentials via User Secrets or environment variables."));
        }

        return Result.Success(client);
    }

    public IReadOnlyList<ProviderDescriptor> ListProviders() =>
        _clients.Select(c => c.GetDescriptor()).ToList();
}
