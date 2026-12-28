using EvalDiff.Domain.Common;

namespace EvalDiff.Domain.Evaluations;

public sealed class EvalCaseResult : BaseEntity
{
    private EvalCaseResult() { }

    public EvalCaseResult(
        Guid evalRunId,
        Guid testCaseId,
        string actualOutput,
        bool passed,
        long latencyMs,
        int inputTokens,
        int outputTokens,
        decimal costUsd,
        string verdictsJson,
        string traceJson = "[]",
        int trialCount = 1,
        int passedTrials = -1,
        string trialsJson = "[]")
    {
        var effectiveTrialCount = Math.Max(1, trialCount);
        var effectivePassedTrials = passedTrials >= 0
            ? Math.Clamp(passedTrials, 0, effectiveTrialCount)
            : (passed ? effectiveTrialCount : 0);

        EvalRunId = evalRunId;
        TestCaseId = testCaseId;
        ActualOutput = actualOutput;
        // Strict reliability: when k > 1, a case is Passed only if ALL k trials passed (pass^k).
        Passed = effectiveTrialCount == 1 ? passed : effectivePassedTrials == effectiveTrialCount;
        LatencyMs = latencyMs;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        CostUsd = costUsd;
        VerdictsJson = verdictsJson;
        TraceJson = string.IsNullOrWhiteSpace(traceJson) ? "[]" : traceJson;
        TrialCount = effectiveTrialCount;
        PassedTrials = effectivePassedTrials;
        TrialPassRate = Math.Round(effectivePassedTrials / (double)effectiveTrialCount, 4);
        IsFlaky = effectiveTrialCount > 1 && effectivePassedTrials > 0 && effectivePassedTrials < effectiveTrialCount;
        TrialsJson = string.IsNullOrWhiteSpace(trialsJson) ? "[]" : trialsJson;
    }

    public Guid EvalRunId { get; private set; }
    public Guid TestCaseId { get; private set; }
    public string ActualOutput { get; private set; } = string.Empty;
    public bool Passed { get; private set; }
    public long LatencyMs { get; private set; }
    public int InputTokens { get; private set; }
    public int OutputTokens { get; private set; }
    public decimal CostUsd { get; private set; }
    public string VerdictsJson { get; private set; } = "[]";
    public string TraceJson { get; private set; } = "[]";
    public int TrialCount { get; private set; } = 1;
    public int PassedTrials { get; private set; }
    public double TrialPassRate { get; private set; }
    public bool IsFlaky { get; private set; }
    public string TrialsJson { get; private set; } = "[]";
}
