using EvalDiff.Application.Evaluations.Evaluators;
using EvalDiff.Domain.Datasets;

namespace EvalDiff.UnitTests.Evaluations;

public sealed class DeterministicEvaluatorTests
{
    [Fact]
    public async Task ValidJsonEvaluator_Passes_WhenOutputIsValidJson()
    {
        var evaluator = new ValidJsonEvaluator();
        var testCase = TestCase.Create(Guid.NewGuid(), "Return JSON", requireValidJson: true).Value;

        var verdict = await evaluator.EvaluateAsync(testCase, """{"status":"ok"}""");

        Assert.True(verdict.Passed);
        Assert.Equal("ValidJson", verdict.EvaluatorName);
    }

    [Fact]
    public async Task ValidJsonEvaluator_Fails_WhenOutputIsPlainText()
    {
        var evaluator = new ValidJsonEvaluator();
        var testCase = TestCase.Create(Guid.NewGuid(), "Return JSON", requireValidJson: true).Value;

        var verdict = await evaluator.EvaluateAsync(testCase, "not valid json");

        Assert.False(verdict.Passed);
    }

    [Fact]
    public async Task ContainsExpectedEvaluator_IsCaseInsensitive()
    {
        var evaluator = new ContainsExpectedEvaluator();
        var testCase = TestCase.Create(Guid.NewGuid(), "Question", expectedOutput: "refund policy").Value;

        var verdict = await evaluator.EvaluateAsync(testCase, "According to our REFUND POLICY, you have 30 days.");

        Assert.True(verdict.Passed);
    }
}
