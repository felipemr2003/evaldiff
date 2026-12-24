using EvalDiff.Application.Datasets;
using EvalDiff.Domain.Common;
using EvalDiff.Domain.Datasets;
using EvalDiff.Domain.Evaluations;

namespace EvalDiff.Application.Evaluations;

/// <summary>
/// Compares a Baseline EvalRun against a Candidate EvalRun on the same dataset,
/// computing quality/latency/FinOps deltas, case-level regressions, and a Release Gate verdict.
/// </summary>
public sealed class RunComparisonService(
    IEvalRunRepository evalRuns,
    IDatasetRepository datasets) : IRunComparisonService
{
    public async Task<Result<RunComparisonDto>> CompareRunsAsync(
        Guid baselineRunId,
        Guid candidateRunId,
        ReleaseGatePolicy? policy = null,
        CancellationToken cancellationToken = default)
    {
        if (baselineRunId == Guid.Empty || candidateRunId == Guid.Empty)
        {
            return Result.Failure<RunComparisonDto>(
                Error.Validation("RunComparison.InvalidRunId", "Both baselineId and candidateId are required."));
        }

        if (baselineRunId == candidateRunId)
        {
            return Result.Failure<RunComparisonDto>(
                Error.Validation("RunComparison.SameRun", "Baseline and candidate run IDs must be different."));
        }

        var effectivePolicy = policy ?? new ReleaseGatePolicy();
        var policyValidation = ValidatePolicy(effectivePolicy);
        if (policyValidation.IsFailure)
        {
            return Result.Failure<RunComparisonDto>(policyValidation.Error);
        }

        var baseline = await evalRuns.GetByIdWithResultsAsync(baselineRunId, cancellationToken);
        if (baseline is null)
        {
            return Result.Failure<RunComparisonDto>(
                Error.NotFound("RunComparison.BaselineNotFound", $"Baseline EvalRun '{baselineRunId}' was not found."));
        }

        var candidate = await evalRuns.GetByIdWithResultsAsync(candidateRunId, cancellationToken);
        if (candidate is null)
        {
            return Result.Failure<RunComparisonDto>(
                Error.NotFound("RunComparison.CandidateNotFound", $"Candidate EvalRun '{candidateRunId}' was not found."));
        }

        if (baseline.DatasetId != candidate.DatasetId)
        {
            return Result.Failure<RunComparisonDto>(
                Error.Validation(
                    "RunComparison.DatasetMismatch",
                    "Baseline and candidate runs must belong to the same dataset."));
        }

        if (baseline.Status != EvalRunStatus.Completed || candidate.Status != EvalRunStatus.Completed)
        {
            return Result.Failure<RunComparisonDto>(
                Error.Validation(
                    "RunComparison.RunNotCompleted",
                    "Both baseline and candidate runs must be Completed before comparison."));
        }

        var dataset = await datasets.GetByIdWithCasesAsync(baseline.DatasetId, cancellationToken);
        var testCasesById = dataset?.TestCases.ToDictionary(tc => tc.Id) ?? new Dictionary<Guid, TestCase>();

        var comparison = Compare(baseline, candidate, testCasesById, effectivePolicy);
        return Result.Success(comparison);
    }

    public static RunComparisonDto Compare(
        EvalRun baseline,
        EvalRun candidate,
        IReadOnlyDictionary<Guid, TestCase> testCasesById,
        ReleaseGatePolicy policy)
    {
        var baselineByCase = baseline.Results
            .GroupBy(r => r.TestCaseId)
            .ToDictionary(g => g.Key, g => g.First());
        var candidateByCase = candidate.Results
            .GroupBy(r => r.TestCaseId)
            .ToDictionary(g => g.Key, g => g.First());

        var allCaseIds = baselineByCase.Keys
            .Union(candidateByCase.Keys)
            .ToList();

        var caseDiffs = new List<CaseDiffDto>(allCaseIds.Count);
        foreach (var caseId in allCaseIds)
        {
            baselineByCase.TryGetValue(caseId, out var baseRes);
            candidateByCase.TryGetValue(caseId, out var candRes);
            testCasesById.TryGetValue(caseId, out var testCase);

            var status = ClassifyStatus(baseRes?.Passed, candRes?.Passed);
            caseDiffs.Add(new CaseDiffDto(
                TestCaseId: caseId,
                Input: testCase?.Input ?? $"TestCase {caseId.ToString()[..8]}",
                ExpectedContext: testCase?.ExpectedContext,
                Status: status,
                BaselinePassed: baseRes?.Passed,
                CandidatePassed: candRes?.Passed,
                BaselineOutput: baseRes?.ActualOutput,
                CandidateOutput: candRes?.ActualOutput,
                BaselineLatencyMs: baseRes?.LatencyMs,
                CandidateLatencyMs: candRes?.LatencyMs,
                BaselineCostUsd: baseRes?.CostUsd,
                CandidateCostUsd: candRes?.CostUsd,
                BaselineVerdictsJson: baseRes?.VerdictsJson,
                CandidateVerdictsJson: candRes?.VerdictsJson));
        }

        var orderedCases = caseDiffs
            .OrderBy(c => StatusSortOrder(c.Status))
            .ThenBy(c => c.Input, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var regressions = orderedCases.Where(c => c.Status == CaseDiffStatus.Regression).ToList();
        var improvements = orderedCases.Where(c => c.Status == CaseDiffStatus.Improvement).ToList();
        var unchangedPass = orderedCases.Count(c => c.Status == CaseDiffStatus.UnchangedPass);
        var unchangedFail = orderedCases.Count(c => c.Status == CaseDiffStatus.UnchangedFail);
        var addedCount = orderedCases.Count(c => c.Status == CaseDiffStatus.Added);
        var removedCount = orderedCases.Count(c => c.Status == CaseDiffStatus.Removed);

        var passRateDelta = Math.Round(candidate.PassRate - baseline.PassRate, 4);
        var p95DeltaMs = candidate.P95LatencyMs - baseline.P95LatencyMs;
        var costDeltaUsd = Math.Round(candidate.TotalCostUsd - baseline.TotalCostUsd, 8, MidpointRounding.AwayFromZero);

        var baselinePer1k = ProjectCostPer1k(baseline);
        var candidatePer1k = ProjectCostPer1k(candidate);

        var gate = EvaluateGate(baseline, candidate, passRateDelta, regressions.Count, policy);

        return new RunComparisonDto(
            DatasetId: baseline.DatasetId,
            Baseline: ToSummary(baseline),
            Candidate: ToSummary(candidate),
            PassRateDelta: passRateDelta,
            P95LatencyDeltaMs: p95DeltaMs,
            CostDeltaUsd: costDeltaUsd,
            BaselineProjectedCostPer1kUsd: baselinePer1k,
            CandidateProjectedCostPer1kUsd: candidatePer1k,
            TotalCasesCompared: orderedCases.Count,
            RegressionsCount: regressions.Count,
            ImprovementsCount: improvements.Count,
            UnchangedPassCount: unchangedPass,
            UnchangedFailCount: unchangedFail,
            AddedCount: addedCount,
            RemovedCount: removedCount,
            Gate: gate,
            Regressions: regressions,
            Improvements: improvements,
            AllCases: orderedCases);
    }

    private static Result ValidatePolicy(ReleaseGatePolicy policy)
    {
        if (!double.IsFinite(policy.MaxPassRateDrop) || policy.MaxPassRateDrop is < 0.0 or > 1.0)
        {
            return Result.Failure(
                Error.Validation("ReleaseGate.InvalidPassRateDrop", "MaxPassRateDrop must be a finite number between 0.0 and 1.0."));
        }

        if (policy.MaxRegressions < 0)
        {
            return Result.Failure(
                Error.Validation("ReleaseGate.InvalidMaxRegressions", "MaxRegressions must be zero or positive."));
        }

        if (policy.MaxP95LatencyIncreasePct is { } maxLatency && (!double.IsFinite(maxLatency) || maxLatency < 0))
        {
            return Result.Failure(
                Error.Validation("ReleaseGate.InvalidLatencyThreshold", "MaxP95LatencyIncreasePct must be a finite non-negative number."));
        }

        if (policy.MaxCostIncreasePct is < 0)
        {
            return Result.Failure(
                Error.Validation("ReleaseGate.InvalidCostThreshold", "MaxCostIncreasePct cannot be negative."));
        }

        return Result.Success();
    }

    private static ReleaseGateEvaluationDto EvaluateGate(
        EvalRun baseline,
        EvalRun candidate,
        double passRateDelta,
        int regressionsCount,
        ReleaseGatePolicy policy)
    {
        var violations = new List<string>();

        if (regressionsCount > policy.MaxRegressions)
        {
            violations.Add(
                $"Detected {regressionsCount} regression(s) (PASS -> FAIL), exceeding max allowed ({policy.MaxRegressions}).");
        }

        var passRateDrop = Math.Round(-passRateDelta, 4);
        if (passRateDrop > policy.MaxPassRateDrop)
        {
            violations.Add(
                $"Pass rate dropped by {passRateDrop * 100:F1} percentage points ({baseline.PassRate * 100:F1}% -> {candidate.PassRate * 100:F1}%), exceeding max allowed drop ({policy.MaxPassRateDrop * 100:F1}%).");
        }

        if (policy.MaxP95LatencyIncreasePct.HasValue)
        {
            var maxLatencyPct = (decimal)policy.MaxP95LatencyIncreasePct.Value;
            if (baseline.P95LatencyMs == 0)
            {
                if (candidate.P95LatencyMs > 0)
                {
                    violations.Add(
                        $"p95 latency increased from 0ms to {candidate.P95LatencyMs}ms, exceeding max allowed ({maxLatencyPct:F1}%).");
                }
            }
            else
            {
                var latencyIncreasePct = ((decimal)(candidate.P95LatencyMs - baseline.P95LatencyMs) / baseline.P95LatencyMs) * 100m;
                if (latencyIncreasePct > maxLatencyPct)
                {
                    violations.Add(
                        $"p95 latency increased by {latencyIncreasePct:F1}% ({baseline.P95LatencyMs}ms -> {candidate.P95LatencyMs}ms), exceeding max allowed ({maxLatencyPct:F1}%).");
                }
            }
        }

        if (policy.MaxCostIncreasePct.HasValue)
        {
            if (baseline.TotalCostUsd == 0m)
            {
                if (candidate.TotalCostUsd > 0m)
                {
                    violations.Add(
                        $"Total cost increased from $0.000000 to ${candidate.TotalCostUsd:F6}, exceeding max allowed ({policy.MaxCostIncreasePct.Value:F1}%).");
                }
            }
            else
            {
                var costIncreasePct = ((candidate.TotalCostUsd - baseline.TotalCostUsd) / baseline.TotalCostUsd) * 100m;
                if (costIncreasePct > policy.MaxCostIncreasePct.Value)
                {
                    violations.Add(
                        $"Total cost increased by {costIncreasePct:F1}% (${baseline.TotalCostUsd:F6} -> ${candidate.TotalCostUsd:F6}), exceeding max allowed ({policy.MaxCostIncreasePct.Value:F1}%).");
                }
            }
        }

        return new ReleaseGateEvaluationDto(violations.Count == 0, violations);
    }

    private static string ClassifyStatus(bool? baselinePassed, bool? candidatePassed) =>
        (baselinePassed, candidatePassed) switch
        {
            (true, false) => CaseDiffStatus.Regression,
            (false, true) => CaseDiffStatus.Improvement,
            (true, true) => CaseDiffStatus.UnchangedPass,
            (false, false) => CaseDiffStatus.UnchangedFail,
            (null, not null) => CaseDiffStatus.Added,
            (not null, null) => CaseDiffStatus.Removed,
            _ => CaseDiffStatus.UnchangedFail
        };

    private static int StatusSortOrder(string status) => status switch
    {
        CaseDiffStatus.Regression => 0,
        CaseDiffStatus.UnchangedFail => 1,
        CaseDiffStatus.Improvement => 2,
        CaseDiffStatus.UnchangedPass => 3,
        CaseDiffStatus.Added => 4,
        _ => 5
    };

    private static decimal ProjectCostPer1k(EvalRun run)
    {
        if (run.Results.Count == 0)
        {
            return 0m;
        }

        return Math.Round((run.TotalCostUsd / run.Results.Count) * 1000m, 4, MidpointRounding.AwayFromZero);
    }

    private static EvalRunSummaryDto ToSummary(EvalRun run) =>
        new(
            run.Id,
            run.DatasetId,
            run.ModelName,
            run.PromptVersion,
            run.Status.ToString(),
            run.PassRate,
            run.TotalCostUsd,
            run.P95LatencyMs,
            run.CreatedAt,
            run.CompletedAt);
}
