namespace EvalDiff.Application.Evaluations;

public sealed record EvalVerdict(
    string EvaluatorName,
    bool Passed,
    string Reason);

public sealed record TriggerEvalRunCommand(
    Guid DatasetId,
    string ModelName,
    string PromptVersion,
    string SystemPrompt);

public sealed record EvalCaseResultDto(
    Guid Id,
    Guid TestCaseId,
    string ActualOutput,
    bool Passed,
    long LatencyMs,
    int InputTokens,
    int OutputTokens,
    decimal CostUsd,
    string VerdictsJson);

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
