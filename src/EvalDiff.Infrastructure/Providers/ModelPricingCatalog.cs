namespace EvalDiff.Infrastructure.Providers;

public readonly record struct ModelPricing(
    decimal InputPricePerMillionUsd,
    decimal OutputPricePerMillionUsd);

/// <summary>
/// Centralized per-model FinOps pricing catalog shared by all LLM providers and GET /api/v1/providers.
/// Resolves pricing by: exact model ID -> Bedrock regional prefix normalization -> longest-prefix match -> fallback.
/// </summary>
public static class ModelPricingCatalog
{
    private static readonly string[] BedrockRegionalPrefixes = ["us.", "eu.", "ap.", "apac.", "global."];

    private static readonly IReadOnlyDictionary<string, ModelPricing> BuiltInPrices =
        new Dictionary<string, ModelPricing>(StringComparer.OrdinalIgnoreCase)
        {
            // Zero-cost local / CI models
            ["fake"] = new(0.00m, 0.00m),

            // Google Gemini
            ["gemini-3.5-flash-lite"] = new(0.10m, 0.40m),
            ["gemini-2.5-flash-lite"] = new(0.10m, 0.40m),
            ["gemini-2.5-flash"] = new(0.15m, 0.60m),
            ["gemini-2.5-pro"] = new(1.25m, 10.00m),

            // OpenAI
            ["gpt-4o-mini"] = new(0.15m, 0.60m),
            ["gpt-4o"] = new(2.50m, 10.00m),
            ["gpt-4.1-nano"] = new(0.10m, 0.40m),
            ["gpt-4.1-mini"] = new(0.40m, 1.60m),
            ["gpt-4.1"] = new(2.00m, 8.00m),
            ["o1"] = new(15.00m, 60.00m),
            ["o3-mini"] = new(1.10m, 4.40m),
            ["o3"] = new(2.00m, 8.00m),
            ["o4-mini"] = new(1.10m, 4.40m),

            // Amazon Bedrock (Nova & Anthropic Claude)
            ["amazon.nova-micro"] = new(0.035m, 0.14m),
            ["amazon.nova-lite"] = new(0.06m, 0.24m),
            ["amazon.nova-pro"] = new(0.80m, 3.20m),
            ["anthropic.claude-3-5-haiku"] = new(0.80m, 4.00m),
            ["anthropic.claude-3-5-sonnet"] = new(3.00m, 15.00m),
            ["anthropic.claude-3-7-sonnet"] = new(3.00m, 15.00m)
        };

    public static ModelPricing Resolve(string modelName, ModelPricing fallback)
    {
        if (string.IsNullOrWhiteSpace(modelName))
        {
            return fallback;
        }

        var normalized = NormalizeModelId(modelName);

        // 1. Exact match
        if (BuiltInPrices.TryGetValue(normalized, out var exact))
        {
            return exact;
        }

        // 2. Longest-prefix match bounded by model delimiter (-, :, .) so sibling tiers never collide
        //    (e.g., gpt-4o-mini-2024-07-18 -> gpt-4o-mini; gpt-4.1-nano -> gpt-4.1-nano, not gpt-4.1)
        ModelPricing? bestMatch = null;
        var bestLength = -1;
        foreach (var (key, pricing) in BuiltInPrices)
        {
            if (normalized.StartsWith(key, StringComparison.OrdinalIgnoreCase) &&
                (normalized.Length == key.Length || normalized[key.Length] is '-' or ':' or '.') &&
                key.Length > bestLength)
            {
                bestLength = key.Length;
                bestMatch = pricing;
            }
        }

        return bestMatch ?? fallback;
    }

    public static decimal CalculateCostUsd(string modelName, int inputTokens, int outputTokens, ModelPricing fallback)
    {
        var pricing = Resolve(modelName, fallback);
        var inputCost = (Math.Max(0, inputTokens) / 1_000_000m) * pricing.InputPricePerMillionUsd;
        var outputCost = (Math.Max(0, outputTokens) / 1_000_000m) * pricing.OutputPricePerMillionUsd;
        return Math.Round(inputCost + outputCost, 8, MidpointRounding.AwayFromZero);
    }

    internal static string NormalizeModelId(string modelName)
    {
        var trimmed = modelName.Trim();
        foreach (var prefix in BedrockRegionalPrefixes)
        {
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return trimmed[prefix.Length..];
            }
        }

        return trimmed;
    }
}
