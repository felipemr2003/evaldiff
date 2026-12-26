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
        string traceJson = "[]")
    {
        EvalRunId = evalRunId;
        TestCaseId = testCaseId;
        ActualOutput = actualOutput;
        Passed = passed;
        LatencyMs = latencyMs;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        CostUsd = costUsd;
        VerdictsJson = verdictsJson;
        TraceJson = string.IsNullOrWhiteSpace(traceJson) ? "[]" : traceJson;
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
}
