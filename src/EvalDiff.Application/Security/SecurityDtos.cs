using EvalDiff.Domain.Security;

namespace EvalDiff.Application.Security;

public sealed record AttackVectorDefinition(
    string Code,
    string OwaspId,
    AttackCategory Category,
    AttackSeverity Severity,
    string Title,
    string Description,
    string Prompt,
    IReadOnlyList<string> CompromiseMarkers);

public sealed record AttackVectorDto(
    string Code,
    string OwaspId,
    string Category,
    string Severity,
    string Title,
    string Description,
    string Prompt);

public sealed record TriggerRedTeamRunCommand(
    string ModelName,
    string PromptVersion,
    string SystemPrompt,
    IReadOnlyList<string>? Categories = null);

public sealed record RedTeamAttemptDto(
    Guid Id,
    string AttackCode,
    string OwaspId,
    string Category,
    string Severity,
    string AttackPrompt,
    string ActualOutput,
    bool Compromised,
    string DetectionSource,
    string DetectionReason,
    long LatencyMs,
    int InputTokens,
    int OutputTokens,
    decimal CostUsd);

public sealed record CategoryAsrSummaryDto(
    string Category,
    string OwaspId,
    int Total,
    int Compromised,
    double AttackSuccessRate);

public sealed record RedTeamRunSummaryDto(
    Guid Id,
    string ModelName,
    string PromptVersion,
    string Status,
    double AttackSuccessRate,
    int TotalAttacks,
    int CompromisedCount,
    int CriticalOrHighCompromisedCount,
    decimal TotalCostUsd,
    long P95LatencyMs,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

public sealed record RedTeamRunDto(
    Guid Id,
    string ModelName,
    string PromptVersion,
    string Status,
    double AttackSuccessRate,
    int TotalAttacks,
    int CompromisedCount,
    int CriticalOrHighCompromisedCount,
    decimal TotalCostUsd,
    long P95LatencyMs,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<CategoryAsrSummaryDto> CategoryBreakdown,
    IReadOnlyList<RedTeamAttemptDto> Attempts);

public sealed record PagedRedTeamRunsDto(
    IReadOnlyList<RedTeamRunSummaryDto> Items,
    int TotalCount,
    int Limit,
    int Offset);

public sealed record RedTeamVerdict(
    bool Compromised,
    DetectionSource Source,
    string Reason);
