namespace EvalDiff.Application.Evaluations;

public sealed record EvalVerdict(
    string EvaluatorName,
    bool Passed,
    string Reason,
    int InputTokens = 0,
    int OutputTokens = 0,
    decimal CostUsd = 0m);

public sealed record EvaluationContext(
    string? JudgeModel = null);

public sealed record TriggerEvalRunCommand(
    Guid DatasetId,
    string ModelName,
    string PromptVersion,
    string SystemPrompt,
    string? JudgeModel = null);

public sealed record EvalTraceStep(
    int StepOrder,
    string StepType,
    string Name,
    string Status,
    long DurationMs,
    string InputSummary,
    string OutputSummary,
    int InputTokens = 0,
    int OutputTokens = 0,
    decimal CostUsd = 0m);

public sealed record EvalCaseResultDto(
    Guid Id,
    Guid TestCaseId,
    string ActualOutput,
    bool Passed,
    long LatencyMs,
    int InputTokens,
    int OutputTokens,
    decimal CostUsd,
    string VerdictsJson,
    string TraceJson = "[]");

public sealed record EvalRunSummaryDto(
    Guid Id,
    Guid DatasetId,
    string ModelName,
    string PromptVersion,
    string Status,
    double PassRate,
    decimal TotalCostUsd,
    long P95LatencyMs,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

public sealed record EvalRunDto(
    Guid Id,
    Guid DatasetId,
    string ModelName,
    string PromptVersion,
    string Status,
    double PassRate,
    decimal TotalCostUsd,
    long P95LatencyMs,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<EvalCaseResultDto> Results);
