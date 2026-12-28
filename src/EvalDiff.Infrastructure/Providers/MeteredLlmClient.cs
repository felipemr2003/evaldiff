using System.Diagnostics;
using EvalDiff.Application.Providers;
using EvalDiff.Infrastructure.Telemetry;

namespace EvalDiff.Infrastructure.Providers;

/// <summary>
/// Single decorator wrapping every resolved ILlmClient with:
/// 1) Per-provider Dual Token-Bucket rate limiting (RPM + TPM + post-response reconciliation)
/// 2) OpenTelemetry GenAI Semantic Conventions (gen_ai.*) Activity spans and Metrics.
/// Automatically protects EvaluationService, LlmJudgeEvaluator, RedTeamService, and CalibrationService.
/// </summary>
public sealed class MeteredLlmClient(
    ILlmClient inner,
    ILlmRateLimiter? rateLimiter,
    GenAiTelemetry? telemetry) : ILlmClient
{
    public string ProviderName => inner.ProviderName;
    public bool IsConfigured => inner.IsConfigured;

    public bool SupportsModel(string modelName) => inner.SupportsModel(modelName);
    public ProviderDescriptor GetDescriptor() => inner.GetDescriptor();

    public async Task<LlmResponse> CompleteAsync(
        LlmRequest request,
        CancellationToken cancellationToken = default)
    {
        var model = request.Model?.Trim() ?? string.Empty;
        var estimatedTokens = EstimateRequestTokens(request.SystemPrompt, request.UserPrompt);

        using var activity = telemetry?.StartChatSpan(ProviderName, model, request.Temperature);
        var sw = Stopwatch.StartNew();
        RateLimitLease lease = new(TimeSpan.Zero, estimatedTokens);
        var leaseAcquired = false;

        try
        {
            if (rateLimiter is not null)
            {
                lease = await rateLimiter.AcquireAsync(ProviderName, estimatedTokens, cancellationToken);
                leaseAcquired = true;
            }

            var response = await inner.CompleteAsync(request, cancellationToken);
            sw.Stop();

            var safeInputTokens = Math.Max(0, response.InputTokens);
            var safeOutputTokens = Math.Max(0, response.OutputTokens);

            if (leaseAcquired && rateLimiter is not null)
            {
                rateLimiter.ReconcileTokens(ProviderName, lease.ReservedTokens, safeInputTokens + safeOutputTokens);
            }

            telemetry?.RecordCompletion(
                activity,
                ProviderName,
                model,
                safeInputTokens,
                safeOutputTokens,
                response.CostUsd,
                sw.Elapsed.TotalSeconds,
                lease.WaitDuration.TotalMilliseconds,
                response.BlockedBySafetyFilter);

            return response;
        }
        catch (Exception ex)
        {
            sw.Stop();
            if (leaseAcquired && rateLimiter is not null)
            {
                // Refund estimated TPM reservation on error/cancellation while keeping the 1 RPM attempt spent.
                rateLimiter.ReconcileTokens(ProviderName, lease.ReservedTokens, actualTokens: 0);
            }

            telemetry?.RecordError(
                activity,
                ProviderName,
                model,
                ex,
                sw.Elapsed.TotalSeconds,
                lease.WaitDuration.TotalMilliseconds);
            throw;
        }
    }

    internal static int EstimateRequestTokens(string? systemPrompt, string? userPrompt)
    {
        var charCount = (systemPrompt?.Length ?? 0) + (userPrompt?.Length ?? 0);
        // Heuristic: ~4 chars/token + 256 token completion buffer
        return Math.Max(1, (charCount / 4) + 256);
    }
}
