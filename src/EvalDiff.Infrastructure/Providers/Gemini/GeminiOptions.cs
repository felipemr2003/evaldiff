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

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var urlError = ProviderHttpSecurity.ValidateHttpsBaseUrl(BaseUrl, nameof(BaseUrl), "Providers:Gemini:BaseUrl");
        if (urlError is not null)
        {
            yield return urlError;
        }
    }
}
