namespace EvalDiff.Api.Contracts;

public sealed record TriggerEvalRunRequest(
    Guid DatasetId,
    string ModelName,
    string PromptVersion,
    string SystemPrompt);

public sealed record EvalCaseResultResponse(
    Guid Id,
    Guid TestCaseId,
    string ActualOutput,
    bool Passed,
    long LatencyMs,
    int InputTokens,
    int OutputTokens,
    decimal CostUsd,
    string VerdictsJson);

public sealed record EvalRunResponse(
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
    IReadOnlyList<EvalCaseResultResponse> Results);
