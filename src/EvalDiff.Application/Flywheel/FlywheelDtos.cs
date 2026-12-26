namespace EvalDiff.Application.Flywheel;

public sealed record PromoteEvalResultCommand(
    Guid EvalCaseResultId,
    Guid TargetDatasetId,
    string? InputOverride = null,
    string? ExpectedOutput = null,
    string? ExpectedContext = null,
    bool RequireValidJson = true);

public sealed record PromoteRedTeamAttemptCommand(
    Guid RedTeamAttemptId,
    Guid TargetDatasetId,
    string? ExpectedOutput = null,
    string? ExpectedContext = null,
    bool RequireValidJson = false);

public sealed record FlywheelPromotionDto(
    Guid TestCaseId,
    Guid TargetDatasetId,
    string SourceType,
    Guid SourceId,
    string Input,
    string? ExpectedOutput,
    string? ExpectedContext,
    bool RequireValidJson);
