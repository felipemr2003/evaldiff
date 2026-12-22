namespace EvalDiff.Core.Models;

public sealed record EvalVerdict(
    string EvaluatorName,
    bool Passed,
    string Reason);
