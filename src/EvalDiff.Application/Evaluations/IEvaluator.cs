using EvalDiff.Domain.Datasets;

namespace EvalDiff.Application.Evaluations;

public interface IEvaluator
{
    string Name { get; }
    bool CanEvaluate(TestCase testCase);
    Task<EvalVerdict> EvaluateAsync(
        TestCase testCase,
        string actualOutput,
        CancellationToken cancellationToken = default);
    Task<EvalVerdict> EvaluateAsync(
        TestCase testCase,
        string actualOutput,
        EvaluationContext? context,
        CancellationToken cancellationToken = default) =>
        EvaluateAsync(testCase, actualOutput, cancellationToken);
}
