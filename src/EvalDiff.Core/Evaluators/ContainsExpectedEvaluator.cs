using EvalDiff.Core.Entities;
using EvalDiff.Core.Interfaces;
using EvalDiff.Core.Models;

namespace EvalDiff.Core.Evaluators;

public sealed class ContainsExpectedEvaluator : IEvaluator
{
    public string Name => "ContainsExpected";

    public bool CanEvaluate(TestCase testCase) => !string.IsNullOrWhiteSpace(testCase.ExpectedOutput);

    public Task<EvalVerdict> EvaluateAsync(
        TestCase testCase,
        string actualOutput,
        CancellationToken cancellationToken = default)
    {
        var expected = testCase.ExpectedOutput!;
        var passed = actualOutput.Contains(expected, StringComparison.OrdinalIgnoreCase);
        var reason = passed
            ? $"Output contains expected text '{expected}'."
            : $"Expected output to contain '{expected}'.";

        return Task.FromResult(new EvalVerdict(Name, passed, reason));
    }
}
