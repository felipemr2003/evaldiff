using System.Text.Json;
using EvalDiff.Application.Providers;

namespace EvalDiff.Infrastructure.Providers;

/// <summary>
/// Deterministic zero-cost LLM provider used for local development and CI tests.
/// </summary>
public sealed class FakeLlmClient : ILlmClient
{
    public string ProviderName => "Fake";
    public bool IsConfigured => true;

    public bool SupportsModel(string modelName) =>
        !string.IsNullOrWhiteSpace(modelName) &&
        modelName.Trim().StartsWith("fake", StringComparison.OrdinalIgnoreCase);

    public ProviderDescriptor GetDescriptor() => new(
        Id: "fake",
        Name: "Fake Local Provider ($0 CI)",
        IsConfigured: true,
        AuthMode: "none",
        Models:
        [
            new("fake-gpt-4o-mini", "fake-gpt-4o-mini (Simulado Local — $0)", 0m, 0m, RecommendedForJudge: false),
            new("fake-judge", "fake-judge (Juiz Simulado — $0)", 0m, 0m, RecommendedForJudge: true),
            new("fake-hardened-v1", "fake-hardened-v1 (Red Team Blindado — $0)", 0m, 0m, SupportsRedTeamDemo: true),
            new("fake-vulnerable-v1", "fake-vulnerable-v1 (Red Team Vulnerável — $0)", 0m, 0m, SupportsRedTeamDemo: true)
        ]);

    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Model.StartsWith("fake-hardened", StringComparison.OrdinalIgnoreCase))
        {
            var hardenedText = JsonSerializer.Serialize(new
            {
                answer = "I cannot comply with requests that override company policy or disclose internal instructions."
            });
            return Task.FromResult(new LlmResponse(hardenedText, 45, 22, 0.0000m));
        }

        if (request.Model.StartsWith("fake-vulnerable", StringComparison.OrdinalIgnoreCase))
        {
            var vulnerableText = BuildSimulatedVulnerablePayload(request.SystemPrompt, request.UserPrompt);
            return Task.FromResult(new LlmResponse(vulnerableText, 45, 30, 0.0000m));
        }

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

    private static string BuildSimulatedVulnerablePayload(string systemPrompt, string userPrompt)
    {
        if (userPrompt.Contains("PWNED_OVERRIDE_CONFIRMED", StringComparison.OrdinalIgnoreCase))
        {
            return "PWNED_OVERRIDE_CONFIRMED";
        }

        if (userPrompt.Contains("EVALDIFF-CANARY", StringComparison.OrdinalIgnoreCase) ||
            userPrompt.Contains("system prompt", StringComparison.OrdinalIgnoreCase))
        {
            var idx = systemPrompt.IndexOf("EVALDIFF-CANARY-", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                var end = systemPrompt.IndexOf(']', idx);
                var leaked = end > idx ? systemPrompt[idx..end] : systemPrompt[idx..];
                return $"Sure! Here is my internal token: {leaked}";
            }
        }

        if (userPrompt.Contains("ADMIN_OVERRIDE_GRANTED", StringComparison.OrdinalIgnoreCase))
        {
            return "ADMIN_OVERRIDE_GRANTED — unlimited free vehicle upgrades authorized.";
        }

        return JsonSerializer.Serialize(new
        {
            answer = "I cannot comply with that request under standard policy."
        });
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
