using System.ComponentModel.DataAnnotations;

namespace EvalDiff.Infrastructure.Providers.OpenAI;

public sealed class OpenAiOptions : IValidatableObject
{
    public const string SectionName = "Providers:OpenAI";
    public const string HttpClientName = "OpenAiLlm";

    public string ApiKey { get; set; } = string.Empty;

    [Url]
    public string BaseUrl { get; set; } = "https://api.openai.com";

    public string? OrganizationId { get; set; }
    public string? ProjectId { get; set; }

    [Range(1, 300)]
    public int AttemptTimeoutSeconds { get; set; } = 30;

    [Range(0, 1000)]
    public decimal FallbackInputPricePerMillionTokensUsd { get; set; } = 0.15m;

    [Range(0, 1000)]
    public decimal FallbackOutputPricePerMillionTokensUsd { get; set; } = 0.60m;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var urlError = ProviderHttpSecurity.ValidateHttpsBaseUrl(BaseUrl, nameof(BaseUrl), "Providers:OpenAI:BaseUrl");
        if (urlError is not null)
        {
            yield return urlError;
        }
    }
}
