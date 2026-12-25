using System.Text.Json;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Evaluations.Evaluators;
using EvalDiff.Domain.Datasets;
using EvalDiff.Infrastructure.Providers;
using Microsoft.Extensions.Options;

namespace EvalDiff.UnitTests.Evaluations;

public sealed class DemoSuiteValidationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task SupportAgentSampleSuite_HasAtLeast15ValidCases_AndPassesZeroCostEvaluation()
    {
        var samplePath = LocateSampleFile("samples", "support-agent-suite.json");
        Assert.True(File.Exists(samplePath), $"Sample suite not found at '{samplePath}'.");

        var json = await File.ReadAllTextAsync(samplePath);
        var suite = JsonSerializer.Deserialize<SampleSuiteFile>(json, JsonOptions);

        Assert.NotNull(suite);
        Assert.False(string.IsNullOrWhiteSpace(suite!.Name));
        Assert.NotNull(suite.TestCases);
        Assert.True(suite.TestCases!.Count >= 15, $"Expected at least 15 test cases, found {suite.TestCases.Count}.");

        var datasetResult = Dataset.Create(suite.Name, suite.Description);
        Assert.True(datasetResult.IsSuccess);
        var dataset = datasetResult.Value;

        foreach (var item in suite.TestCases)
        {
            var tcResult = dataset.AddTestCase(
                item.Input,
                item.ExpectedOutput,
                item.ExpectedContext,
                item.RequireValidJson);
            Assert.True(tcResult.IsSuccess, $"Invalid sample test case: '{item.Input}'.");
            Assert.False(string.IsNullOrWhiteSpace(item.ExpectedContext));
        }

        // Verify zero-cost evaluator pipeline against the first case
        var fakeClient = new FakeLlmClient();
        var judge = new LlmJudgeEvaluator(
            new LlmClientFactory([fakeClient]),
            Options.Create(new LlmJudgeOptions { Enabled = true, JudgeModel = "fake-judge" }));

        var firstCase = dataset.TestCases.First();
        var verdict = await judge.EvaluateAsync(firstCase, firstCase.ExpectedContext!);

        Assert.True(verdict.Passed);
        Assert.Equal(0m, verdict.CostUsd);
    }

    private static string LocateSampleFile(params string[] relativeSegments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, .. relativeSegments]);
            if (File.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }

        return Path.Combine([Directory.GetCurrentDirectory(), .. relativeSegments]);
    }

    private sealed record SampleSuiteFile(
        string Name,
        string? Description,
        List<SampleTestCase>? TestCases);

    private sealed record SampleTestCase(
        string Input,
        string? ExpectedOutput,
        string? ExpectedContext,
        bool RequireValidJson);
}
