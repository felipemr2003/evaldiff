using EvalDiff.Core.Entities;
using EvalDiff.Core.Models;

namespace EvalDiff.Core.Interfaces;

public interface IEvaluator
{
    string Name { get; }
    bool CanEvaluate(TestCase testCase);
    Task<EvalVerdict> EvaluateAsync(TestCase testCase, string actualOutput, CancellationToken cancellationToken = default);
}
