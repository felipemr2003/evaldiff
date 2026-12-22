using System.Text.Json;
using EvalDiff.Core.Interfaces;
using EvalDiff.Core.Models;

namespace EvalDiff.Infra.Llm;

/// <summary>
/// Deterministic zero-cost LLM provider used for local development and CI tests.
/// </summary>
public sealed class FakeLlmClient : ILlmClient
{
    public string ProviderName => "Fake";

    public bool SupportsModel(string modelName) =>
        modelName.StartsWith("fake", StringComparison.OrdinalIgnoreCase);

    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        var payload = JsonSerializer.Serialize(new
        {
            model = request.Model,
            status = "ok",
            answer = $"Simulated response for: {request.UserPrompt}"
        });

        var response = new LlmResponse(
            Text: payload,
            InputTokens: Math.Max(10, request.UserPrompt.Length / 4),
            OutputTokens: Math.Max(12, payload.Length / 4),
            CostUsd: 0.0000m);

        return Task.FromResult(response);
    }
}
