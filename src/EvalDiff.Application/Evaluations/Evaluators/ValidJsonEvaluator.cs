using System.Text.Json;
using EvalDiff.Domain.Datasets;

namespace EvalDiff.Application.Evaluations.Evaluators;

public sealed class ValidJsonEvaluator : IEvaluator
{
    public string Name => "ValidJson";

    public bool CanEvaluate(TestCase testCase) => testCase.RequireValidJson;

    public Task<EvalVerdict> EvaluateAsync(
        TestCase testCase,
        string actualOutput,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var _ = JsonDocument.Parse(actualOutput);
            return Task.FromResult(new EvalVerdict(Name, true, "Output is valid JSON."));
        }
        catch (JsonException ex)
        {
            return Task.FromResult(new EvalVerdict(Name, false, $"Invalid JSON output: {ex.Message}"));
        }
    }
}
