using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Providers;

namespace EvalDiff.Application.Telemetry;

/// <summary>
/// Privacy-safe OpenTelemetry GenAI Semantic Conventions (gen_ai.*) span snapshot.
/// Never stores prompts, completions, canary tokens, or raw provider exception bodies.
/// </summary>
public sealed record GenAiSpanSnapshot(
    string TraceId,
    string SpanId,
    string OperationName,
    string GenAiSystem,
    string Model,
    double Temperature,
    int InputTokens,
    int OutputTokens,
    decimal CostUsd,
    double RateLimitWaitMs,
    double DurationMs,
    bool SafetyBlocked,
    string Status,
    string? ErrorType,
    DateTimeOffset TimestampUtc);

public sealed record GenAiTotalsSnapshot(
    long TotalRequests,
    long TotalInputTokens,
    long TotalOutputTokens,
    decimal TotalCostUsd,
    long TotalSafetyBlocks,
    long TotalErrors,
    double AverageDurationMs,
    double TotalRateLimitWaitMs);

public sealed record GenAiTelemetrySnapshot(
    string SourceName,
    string Version,
    GenAiTotalsSnapshot Totals,
    IReadOnlyList<GenAiSpanSnapshot> RecentSpans);

public sealed record TelemetrySummaryDto(
    WorkerQueueSnapshot Worker,
    IReadOnlyList<ProviderRateLimitSnapshot> RateLimits,
    GenAiTelemetrySnapshot GenAi);

public interface IGenAiTelemetryCollector
{
    GenAiTelemetrySnapshot GetSnapshot();
}
