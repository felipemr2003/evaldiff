namespace EvalDiff.Core.Models;

public sealed record LlmResponse(
    string Text,
    int InputTokens,
    int OutputTokens,
    decimal CostUsd);
