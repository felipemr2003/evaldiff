using EvalDiff.Core.Common;
using EvalDiff.Core.Interfaces;

namespace EvalDiff.Infra.Llm;

public sealed class LlmClientFactory(IEnumerable<ILlmClient> clients) : ILlmClientFactory
{
    private readonly IReadOnlyList<ILlmClient> _clients = clients.ToList();

    public Result<ILlmClient> Resolve(string modelName)
    {
        var client = _clients.FirstOrDefault(c => c.SupportsModel(modelName));
        if (client is null)
        {
            return Result.Failure<ILlmClient>(
                Error.Validation("LlmClient.UnsupportedModel", $"No LLM provider registered for model '{modelName}'."));
        }

        return Result.Success(client);
    }
}
