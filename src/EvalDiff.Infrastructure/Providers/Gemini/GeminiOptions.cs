using System.ComponentModel.DataAnnotations;

namespace EvalDiff.Infrastructure.Providers.Gemini;

public sealed class GeminiOptions : IValidatableObject
{
    public const string SectionName = "Providers:Gemini";
    public const string HttpClientName = "GeminiLlm";

    public string ApiKey { get; set; } = string.Empty;

    [Url]
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta";

    [Range(1, 300)]
    public int AttemptTimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// USD price per 1,000,000 input tokens (default reflects Gemini 2.5 Flash tier).
    /// </summary>
    [Range(0, 1000)]
    public decimal InputPricePerMillionTokensUsd { get; set; } = 0.15m;

    /// <summary>
    /// USD price per 1,000,000 output tokens (default reflects Gemini 2.5 Flash tier).
    /// </summary>
    [Range(0, 1000)]
    public decimal OutputPricePerMillionTokensUsd { get; set; } = 0.60m;

    public decimal CalculateCostUsd(int inputTokens, int outputTokens)
    {
        var inputCost = (inputTokens / 1_000_000m) * InputPricePerMillionTokensUsd;
        var outputCost = (outputTokens / 1_000_000m) * OutputPricePerMillionTokensUsd;
        return Math.Round(inputCost + outputCost, 8, MidpointRounding.AwayFromZero);
    }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult(
                "Providers:Gemini:BaseUrl must use an absolute https:// URL to protect API credentials in transit.",
                [nameof(BaseUrl)]);
        }
    }
}
