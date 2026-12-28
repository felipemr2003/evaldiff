namespace EvalDiff.Application.Evaluations;

public sealed record ReleaseGatePolicy(
    double MaxPassRateDrop = 0.05,
    int MaxRegressions = 0,
    double? MaxP95LatencyIncreasePct = null,
    decimal? MaxCostIncreasePct = null,
    int? MaxFlakyCases = null,
    double? MinPassAllKRate = null);

public sealed record ReleaseGateEvaluationDto(
    bool Passed,
    IReadOnlyList<string> Violations);

public static class CaseDiffStatus
{
    public const string Regression = "Regression";
    public const string Improvement = "Improvement";
    public const string UnchangedPass = "UnchangedPass";
    public const string UnchangedFail = "UnchangedFail";
    public const string Added = "Added";
    public const string Removed = "Removed";
}

public sealed record CaseDiffDto(
    Guid TestCaseId,
    string Input,
    string? ExpectedContext,
    string Status,
    bool? BaselinePassed,
    bool? CandidatePassed,
    string? BaselineOutput,
    string? CandidateOutput,
    long? BaselineLatencyMs,
    long? CandidateLatencyMs,
    decimal? BaselineCostUsd,
    decimal? CandidateCostUsd,
    string? BaselineVerdictsJson,
    string? CandidateVerdictsJson,
    double? BaselineTrialPassRate = null,
    double? CandidateTrialPassRate = null,
    bool? CandidateIsFlaky = null);

public sealed record RunComparisonDto(
    Guid DatasetId,
    EvalRunSummaryDto Baseline,
    EvalRunSummaryDto Candidate,
    double PassRateDelta,
    long P95LatencyDeltaMs,
    decimal CostDeltaUsd,
    decimal BaselineProjectedCostPer1kUsd,
    decimal CandidateProjectedCostPer1kUsd,
    int TotalCasesCompared,
    int RegressionsCount,
    int ImprovementsCount,
    int UnchangedPassCount,
    int UnchangedFailCount,
    int AddedCount,
    int RemovedCount,
    ReleaseGateEvaluationDto Gate,
    IReadOnlyList<CaseDiffDto> Regressions,
    IReadOnlyList<CaseDiffDto> Improvements,
    IReadOnlyList<CaseDiffDto> AllCases,
    double PassAllKDelta = 0.0,
    double PassAtKDelta = 0.0,
    int CandidateFlakyCaseCount = 0);
