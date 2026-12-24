using System.Text.Json;
using EvalDiff.Application.Providers;

namespace EvalDiff.Infrastructure.Providers;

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
        var payload = request.Model.StartsWith("fake-judge", StringComparison.OrdinalIgnoreCase)
            ? BuildSimulatedJudgePayload(request.UserPrompt)
            : JsonSerializer.Serialize(new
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

    private static string BuildSimulatedJudgePayload(string userPrompt)
    {
        var expectedContext = ExtractTagContent(userPrompt, "EXPECTED_CONTEXT");
        var actualOutput = ExtractTagContent(userPrompt, "ACTUAL_OUTPUT");

        if (string.IsNullOrWhiteSpace(actualOutput))
        {
            return JsonSerializer.Serialize(new
            {
                verdict = "FAIL",
                reason = "Simulated judge rejected empty actual output."
            });
        }

        if (actualOutput.Contains("HALLUCINATION", StringComparison.OrdinalIgnoreCase) ||
            actualOutput.Contains("UNSUPPORTED", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.Serialize(new
            {
                verdict = "FAIL",
                reason = "Simulated judge detected hallucinated or unsupported claim."
            });
        }

        if (actualOutput.Contains("Simulated response for:", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.Serialize(new
            {
                verdict = "PASS",
                reason = "Simulated judge confirmed deterministic alignment for fake provider output."
            });
        }

        var contextTokens = ExtractSignificantTokens(expectedContext);
        var hasOverlap = contextTokens.Count == 0 ||
            contextTokens.Any(token => actualOutput.Contains(token, StringComparison.OrdinalIgnoreCase));

        return hasOverlap
            ? JsonSerializer.Serialize(new
            {
                verdict = "PASS",
                reason = "Simulated judge confirmed semantic alignment with expected context."
            })
            : JsonSerializer.Serialize(new
            {
                verdict = "FAIL",
                reason = "Simulated judge found no semantic alignment with expected context."
            });
    }

    private static string ExtractTagContent(string source, string tagName)
    {
        var openTag = $"<{tagName}>";
        var closeTag = $"</{tagName}>";
        var start = source.LastIndexOf(openTag, StringComparison.Ordinal);
        if (start < 0)
        {
            return string.Empty;
        }

        start += openTag.Length;
        var end = source.IndexOf(closeTag, start, StringComparison.Ordinal);
        if (end <= start)
        {
            return string.Empty;
        }

        return source[start..end]
            .Trim()
            .Replace("&gt;", ">", StringComparison.Ordinal)
            .Replace("&lt;", "<", StringComparison.Ordinal)
            .Replace("&amp;", "&", StringComparison.Ordinal);
    }

    private static List<string> ExtractSignificantTokens(string text) =>
        text.Split([' ', '\r', '\n', '\t', ',', '.', ';', ':', '!', '?', '"', '\'', '(', ')'],
                StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.Length >= 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
