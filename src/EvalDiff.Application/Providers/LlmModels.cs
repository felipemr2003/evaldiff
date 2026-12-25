namespace EvalDiff.Application.Providers;

public sealed record LlmRequest(
    string Model,
    string SystemPrompt,
    string UserPrompt,
    double Temperature = 0.0,
    string? ResponseMimeType = null);

public sealed record LlmResponse(
    string Text,
    int InputTokens,
    int OutputTokens,
    decimal CostUsd,
    bool BlockedBySafetyFilter = false,
    string? BlockReason = null);
