using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace EvalDiff.Infrastructure.Providers.Bedrock;

public sealed partial class BedrockOptions : IValidatableObject
{
    public const string SectionName = "Providers:Bedrock";
    public const string HttpClientName = "BedrockLlm";

    [GeneratedRegex(@"^[a-z]{2}(?:-[a-z]+)+-\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex AwsRegionRegex();

    [Required]
    public string Region { get; set; } = "us-east-1";

    /// <summary>
    /// Optional Amazon Bedrock API Bearer token (AWS_BEARER_TOKEN_BEDROCK).
    /// Takes precedence over IAM SigV4 credentials when set.
    /// </summary>
    public string BearerToken { get; set; } = string.Empty;

    public string AccessKeyId { get; set; } = string.Empty;
    public string SecretAccessKey { get; set; } = string.Empty;
    public string? SessionToken { get; set; }

    /// <summary>
    /// Optional Amazon Bedrock Guardrail identifier and version for enterprise safety enforcement.
    /// </summary>
    public string? GuardrailId { get; set; }
    public string? GuardrailVersion { get; set; }

    /// <summary>
    /// Optional HTTPS endpoint override (e.g. VPC endpoint). Defaults to https://bedrock-runtime.{Region}.amazonaws.com.
    /// </summary>
    public string? EndpointOverride { get; set; }

    [Range(1, 300)]
    public int AttemptTimeoutSeconds { get; set; } = 30;

    [Range(0, 1000)]
    public decimal FallbackInputPricePerMillionTokensUsd { get; set; } = 0.80m;

    [Range(0, 1000)]
    public decimal FallbackOutputPricePerMillionTokensUsd { get; set; } = 3.20m;

    public bool UseBearerAuth => !string.IsNullOrWhiteSpace(BearerToken);

    public bool UseSigV4Auth =>
        !UseBearerAuth &&
        !string.IsNullOrWhiteSpace(AccessKeyId) &&
        !string.IsNullOrWhiteSpace(SecretAccessKey);

    public bool IsConfigured => UseBearerAuth || UseSigV4Auth;

    public string AuthMode =>
        UseBearerAuth ? "bearer" :
        UseSigV4Auth ? "sigv4" :
        "sigv4";

    public string ResolveBaseUrl() =>
        !string.IsNullOrWhiteSpace(EndpointOverride)
            ? EndpointOverride.Trim().TrimEnd('/')
            : $"https://bedrock-runtime.{Region.Trim()}.amazonaws.com";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Region) || !AwsRegionRegex().IsMatch(Region.Trim()))
        {
            yield return new ValidationResult(
                "Providers:Bedrock:Region must be a valid AWS region identifier (e.g., us-east-1, sa-east-1).",
                [nameof(Region)]);
        }

        if (!string.IsNullOrWhiteSpace(EndpointOverride))
        {
            var urlError = ProviderHttpSecurity.ValidateHttpsBaseUrl(
                EndpointOverride,
                nameof(EndpointOverride),
                "Providers:Bedrock:EndpointOverride");
            if (urlError is not null)
            {
                yield return urlError;
            }
        }

        // Fail-closed: reject half-configured Bedrock Guardrails so enterprise safety policies never silently drop.
        if (string.IsNullOrWhiteSpace(GuardrailId) != string.IsNullOrWhiteSpace(GuardrailVersion))
        {
            yield return new ValidationResult(
                "Providers:Bedrock:GuardrailId and GuardrailVersion must both be set together or both left empty.",
                [nameof(GuardrailId), nameof(GuardrailVersion)]);
        }

        // Fail-closed: reject half-configured IAM credentials when Bearer auth is not active.
        if (!UseBearerAuth &&
            string.IsNullOrWhiteSpace(AccessKeyId) != string.IsNullOrWhiteSpace(SecretAccessKey))
        {
            yield return new ValidationResult(
                "Providers:Bedrock:AccessKeyId and SecretAccessKey must both be set together for SigV4 authentication.",
                [nameof(AccessKeyId), nameof(SecretAccessKey)]);
        }
    }
}
