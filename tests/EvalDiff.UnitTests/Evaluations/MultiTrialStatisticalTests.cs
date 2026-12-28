using System.Text.Json;
using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Application.Datasets;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Evaluations.Evaluators;
using EvalDiff.Domain.Datasets;
using EvalDiff.Domain.Evaluations;
using EvalDiff.Infrastructure.Providers;
using Microsoft.Extensions.Options;

namespace EvalDiff.UnitTests.Evaluations;

public sealed class MultiTrialStatisticalTests
{
    [Theory]
    [InlineData(5, 0, 1, 0.0)]
    [InlineData(5, 5, 1, 1.0)]
    [InlineData(5, 1, 1, 0.2)]
    [InlineData(5, 2, 2, 0.7)]     // 1 - (3/5)*(2/4) = 1 - 0.3 = 0.7
    [InlineData(5, 2, 4, 1.0)]     // n - c = 3 < m = 4 -> 1.0
    [InlineData(3, 2, 3, 1.0)]
    public void StatisticalMetrics_ComputePassAtM_MatchesExactUnbiasedEstimator(
        int n, int c, int m, double expected)
    {
        var actual = StatisticalMetrics.ComputePassAtM(n, c, m);
        Assert.Equal(expected, actual, 4);
    }

    [Theory]
    [InlineData(4, 2, 2, 0.25)]
    [InlineData(4, 4, 4, 1.0)]
    [InlineData(4, 0, 1, 0.0)]
    public void StatisticalMetrics_ComputePassPowM_ComputesConsistencyDecay(
        int n, int c, int m, double expected)
    {
        var actual = StatisticalMetrics.ComputePassPowM(n, c, m);
        Assert.Equal(expected, actual, 4);
    }

    [Fact]
    public async Task ExecuteRunAsync_MultiTrialWithFlakyModel_ComputesPassAtKPassAllKAndFlakiness()
    {
        var dataset = Dataset.Create("Flaky Test Suite", "Multi-trial test").Value;
        dataset.AddTestCase("How do I cancel?", expectedContext: "Cancel in app 24h before.", requireValidJson: true);
        dataset.AddTestCase("Minimum rental age?", expectedContext: "Minimum age is 21.", requireValidJson: true);

        var fakeClient = new FakeLlmClient();
        var factory = new LlmClientFactory([fakeClient]);
        var judge = new LlmJudgeEvaluator(factory, Options.Create(new LlmJudgeOptions { Enabled = true, JudgeModel = "fake-judge" }));
        var service = new EvaluationService(
            new InMemoryDatasetRepo(dataset),
            new InMemoryEvalRunRepo(),
            new NoOpUnitOfWork(),
            factory,
            [new ValidJsonEvaluator(), judge]);

        var result = await service.ExecuteRunAsync(new TriggerEvalRunCommand(
            DatasetId: dataset.Id,
            ModelName: "fake-flaky-v1",
            PromptVersion: "v3.0.0-flaky",
            SystemPrompt: "Return JSON.",
            JudgeModel: "fake-judge",
            TrialsPerCase: 3,
            Temperature: 0.7));

        Assert.True(result.IsSuccess);
        var run = result.Value;

        Assert.Equal(3, run.TrialsPerCase);
        Assert.Equal(0.7, run.Temperature);
        // fake-flaky-v1 fails on attempt #2 of 3 for each case -> 2/3 trials pass per case
        Assert.Equal(1.0, run.PassAtKRate);      // Both cases solved at least once
        Assert.Equal(0.0, run.PassAllKRate);     // Neither case passed all 3/3 trials
        Assert.Equal(0.6667, run.PassRate, 4);   // Mean trial pass rate = 2/3
        Assert.Equal(2, run.FlakyCaseCount);

        // Verify mathematical invariants
        Assert.True(run.PassAllKRate <= run.PassRate && run.PassRate <= run.PassAtKRate);
        Assert.Equal(
            Math.Round(run.FlakyCaseCount / (double)run.Results.Count, 4),
            Math.Round(run.PassAtKRate - run.PassAllKRate, 4));

        Assert.All(run.Results, r =>
        {
            Assert.Equal(3, r.TrialCount);
            Assert.Equal(2, r.PassedTrials);
            Assert.True(r.IsFlaky);
            Assert.False(r.Passed); // strict reliability (pass^k)
            // Representative output surfaces the failing trial for immediate Trace Inspector / Flywheel triage
            Assert.Contains("HALLUCINATION", r.ActualOutput);
            var trials = JsonSerializer.Deserialize<List<EvalTrialResultDto>>(r.TrialsJson);
            Assert.NotNull(trials);
            Assert.Equal(3, trials!.Count);
        });
    }

    [Fact]
    public async Task ExecuteRunAsync_RejectsInvalidTrialsBudgetAndCrossProviderTemperature()
    {
        var dataset = Dataset.Create("Large Suite", "Budget guard").Value;
        for (var i = 0; i < 6; i++)
        {
            dataset.AddTestCase($"Question {i}");
        }

        var factory = new LlmClientFactory([new FakeLlmClient()]);
        var service = new EvaluationService(
            new InMemoryDatasetRepo(dataset),
            new InMemoryEvalRunRepo(),
            new NoOpUnitOfWork(),
            factory,
            [new ValidJsonEvaluator()],
            Options.Create(new EvalEngineOptions { MaxTotalTrialsPerRun = 10 }));

        // 6 cases * 2 trials = 12 > 10 cap
        var budgetFailure = await service.ExecuteRunAsync(new TriggerEvalRunCommand(
            dataset.Id, "fake-gpt-4o-mini", "v1", "sys", TrialsPerCase: 2));
        Assert.True(budgetFailure.IsFailure);
        Assert.Equal("EvalRun.TrialBudgetExceeded", budgetFailure.Error.Code);

        // Temperature > 1.0 rejected for Bedrock cross-provider safety
        var tempFailure = await service.ExecuteRunAsync(new TriggerEvalRunCommand(
            dataset.Id, "fake-gpt-4o-mini", "v1", "sys", TrialsPerCase: 1, Temperature: 1.5));
        Assert.True(tempFailure.IsFailure);
        Assert.Equal("EvalRun.InvalidTemperature", tempFailure.Error.Code);
    }

    [Fact]
    public void RunComparisonService_NormalizesFinOpsCostPer1kAcrossDifferentK_AndEnforcesFlakyGates()
    {
        var dataset = Dataset.Create("Comparison Suite", "Multi-trial diff").Value;
        var tc = dataset.AddTestCase("Cancel policy?").Value;
        var casesById = dataset.TestCases.ToDictionary(x => x.Id);

        // Baseline: k = 1, $0.001 per single trial -> $1.00 / 1k reqs
        var baseline = EvalRun.Create(dataset.Id, "gpt-4o-mini", "v1", "sys", trialsPerCase: 1).Value;
        baseline.Complete([
            new EvalCaseResult(baseline.Id, tc.Id, "ok", passed: true, latencyMs: 200, 100, 50, costUsd: 0.001m, "[]", "[]", trialCount: 1, passedTrials: 1)
        ]);

        // Candidate: k = 5, 4/5 passed (flaky!), total cost $0.005 across 5 trials -> STILL $1.00 / 1k reqs!
        var candidate = EvalRun.Create(dataset.Id, "gpt-4o-mini", "v2", "sys", trialsPerCase: 5, temperature: 0.7).Value;
        candidate.Complete([
            new EvalCaseResult(candidate.Id, tc.Id, "fail", passed: false, latencyMs: 210, 500, 250, costUsd: 0.005m, "[]", "[]", trialCount: 5, passedTrials: 4)
        ]);

        var diff = RunComparisonService.Compare(
            baseline,
            candidate,
            casesById,
            new ReleaseGatePolicy(
                MaxPassRateDrop: 0.50,
                MaxRegressions: 5,
                MaxP95LatencyIncreasePct: 1e30, // Must NOT throw OverflowException!
                MaxCostIncreasePct: 10m,        // Must NOT trigger false +400% cost violation!
                MaxFlakyCases: 0,
                MinPassAllKRate: 0.90));

        Assert.Equal(1.0000m, diff.BaselineProjectedCostPer1kUsd);
        Assert.Equal(1.0000m, diff.CandidateProjectedCostPer1kUsd);
        Assert.Equal(1, diff.CandidateFlakyCaseCount);
        Assert.False(diff.Gate.Passed);
        Assert.DoesNotContain(diff.Gate.Violations, v => v.Contains("cost", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(diff.Gate.Violations, v => v.Contains("flaky", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(diff.Gate.Violations, v => v.Contains("pass^5", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class InMemoryDatasetRepo(Dataset dataset) : IDatasetRepository
    {
        public Task AddAsync(Dataset d, CancellationToken ct = default) => Task.CompletedTask;
        public Task<Dataset?> GetByIdWithCasesAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult<Dataset?>(id == dataset.Id ? dataset : null);
        public Task<TestCase?> GetTestCaseByIdAsync(Guid testCaseId, CancellationToken ct = default) =>
            Task.FromResult(dataset.TestCases.FirstOrDefault(tc => tc.Id == testCaseId));
        public Task<IReadOnlyList<Dataset>> ListAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Dataset>>([dataset]);
    }

    private sealed class InMemoryEvalRunRepo : IEvalRunRepository
    {
        public Task AddAsync(EvalRun run, CancellationToken ct = default) => Task.CompletedTask;
        public Task<EvalRun?> GetByIdWithResultsAsync(Guid id, CancellationToken ct = default) => Task.FromResult<EvalRun?>(null);
        public Task<EvalRun?> GetForUpdateAsync(Guid id, CancellationToken ct = default) => Task.FromResult<EvalRun?>(null);
        public Task<EvalCaseResult?> GetCaseResultByIdAsync(Guid caseResultId, CancellationToken ct = default) => Task.FromResult<EvalCaseResult?>(null);
        public Task<IReadOnlyList<EvalRun>> ListByDatasetAsync(Guid datasetId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<EvalRun>>([]);
        public Task AddCaseResultsAsync(IEnumerable<EvalCaseResult> results, CancellationToken ct = default) => Task.CompletedTask;
        public Task<bool> TryTransitionStatusAsync(Guid id, EvalRunStatus expectedStatus, EvalRunStatus newStatus, string? failureReason = null, DateTimeOffset? completedAt = null, CancellationToken ct = default) => Task.FromResult(true);
        public Task<int> MarkOrphanedRunsAsFailedAsync(bool includePending, DateTimeOffset createdBeforeUtc, string reason, CancellationToken ct = default) => Task.FromResult(0);
    }

    private sealed class NoOpUnitOfWork : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(1);
    }
}
