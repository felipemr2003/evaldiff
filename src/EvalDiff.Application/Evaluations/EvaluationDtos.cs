namespace EvalDiff.Application.Evaluations;

public sealed record EvalVerdict(
    string EvaluatorName,
    bool Passed,
    string Reason,
    int InputTokens = 0,
    int OutputTokens = 0,
    decimal CostUsd = 0m);

public sealed record EvaluationContext(
    string? JudgeModel = null,
    double? SemanticSimilarityThreshold = null);

public sealed record TriggerEvalRunCommand(
    Guid DatasetId,
    string ModelName,
    string PromptVersion,
    string SystemPrompt,
    string? JudgeModel = null,
    int TrialsPerCase = 1,
    double? Temperature = null);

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

public sealed record EvalTrialResultDto(
    int TrialIndex,
    bool Passed,
    string ActualOutput,
    long LatencyMs,
    int InputTokens,
    int OutputTokens,
    decimal CostUsd,
    IReadOnlyList<EvalVerdict> Verdicts,
    IReadOnlyList<EvalTraceStep> Trace);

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
    string TraceJson = "[]",
    int TrialCount = 1,
    int PassedTrials = 0,
    double TrialPassRate = 0.0,
    bool IsFlaky = false,
    string TrialsJson = "[]");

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
    DateTimeOffset? CompletedAt,
    int TrialsPerCase = 1,
    double Temperature = 0.0,
    double PassAtKRate = 0.0,
    double PassAllKRate = 0.0,
    int FlakyCaseCount = 0,
    string? FailureReason = null);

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
    IReadOnlyList<EvalCaseResultDto> Results,
    int TrialsPerCase = 1,
    double Temperature = 0.0,
    double PassAtKRate = 0.0,
    double PassAllKRate = 0.0,
    int FlakyCaseCount = 0,
    string? FailureReason = null);
