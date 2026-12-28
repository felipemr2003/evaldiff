using System.ComponentModel.DataAnnotations;

namespace EvalDiff.Application.Providers;

public sealed record RateLimitLease(
    TimeSpan WaitDuration,
    int ReservedTokens);

public sealed record ProviderRateLimitSnapshot(
    string Provider,
    bool Enabled,
    int RequestsPerMinute,
    double AvailableRpmTokens,
    int TokensPerMinute,
    double AvailableTpmTokens,
    long TotalRequests,
    long ThrottledRequests,
    double TotalWaitMs);

/// <summary>
/// Dual Token-Bucket rate limiter (RPM + TPM) protecting LLM provider quotas against HTTP 429 bursts.
/// </summary>
public interface ILlmRateLimiter
{
    ValueTask<RateLimitLease> AcquireAsync(
        string providerName,
        int estimatedTokens,
        CancellationToken cancellationToken = default);

    void ReconcileTokens(
        string providerName,
        int estimatedTokens,
        int actualTokens);

    IReadOnlyList<ProviderRateLimitSnapshot> GetSnapshots();
}

public sealed class ProviderRateLimitPolicy
{
    public bool Enabled { get; set; } = true;

    [Range(1, 100_000)]
    public int RequestsPerMinute { get; set; } = 60;

    [Range(1, 100_000_000)]
    public int TokensPerMinute { get; set; } = 200_000;
}

public sealed class LlmRateLimitOptions : IValidatableObject
{
    public const string SectionName = "RateLimits";

    public bool Enabled { get; set; } = true;

    public Dictionary<string, ProviderRateLimitPolicy> Providers { get; set; } =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Gemini"] = new() { Enabled = true, RequestsPerMinute = 15, TokensPerMinute = 250_000 },
            ["OpenAI"] = new() { Enabled = true, RequestsPerMinute = 60, TokensPerMinute = 200_000 },
            ["Bedrock"] = new() { Enabled = true, RequestsPerMinute = 30, TokensPerMinute = 150_000 },
            ["Fake"] = new() { Enabled = false, RequestsPerMinute = 10_000, TokensPerMinute = 10_000_000 }
        };

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        foreach (var (provider, policy) in Providers)
        {
            if (policy is null)
            {
                yield return new ValidationResult($"RateLimits:Providers:{provider} must not be null.");
                continue;
            }

            if (policy.RequestsPerMinute is < 1 or > 100_000)
            {
                yield return new ValidationResult(
                    $"RateLimits:Providers:{provider}:RequestsPerMinute must be between 1 and 100,000.");
            }

            if (policy.TokensPerMinute is < 1 or > 100_000_000)
            {
                yield return new ValidationResult(
                    $"RateLimits:Providers:{provider}:TokensPerMinute must be between 1 and 100,000,000.");
            }
        }
    }
}
