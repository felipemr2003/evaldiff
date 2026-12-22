namespace EvalDiff.Core.Models;

public sealed record LlmRequest(
    string Model,
    string SystemPrompt,
    string UserPrompt,
    double Temperature = 0.0);
