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

public sealed record ModelDescriptor(
    string Id,
    string DisplayName,
    decimal InputPricePerMillionUsd,
    decimal OutputPricePerMillionUsd,
    bool RecommendedForJudge = false,
    bool SupportsRedTeamDemo = false);

public sealed record ProviderDescriptor(
    string Id,
    string Name,
    bool IsConfigured,
    string AuthMode,
    IReadOnlyList<ModelDescriptor> Models);

public sealed record ProviderCatalogDto(
    IReadOnlyList<ProviderDescriptor> Providers);
