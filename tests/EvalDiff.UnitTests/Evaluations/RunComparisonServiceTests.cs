using EvalDiff.Application.Datasets;
using EvalDiff.Application.Evaluations;
using EvalDiff.Domain.Common;
using EvalDiff.Domain.Datasets;
using EvalDiff.Domain.Evaluations;

namespace EvalDiff.UnitTests.Evaluations;

public sealed class RunComparisonServiceTests
{
    [Fact]
    public async Task CompareRunsAsync_DetectsRegressionsImprovementsAndFinOpsDeltas_AndBlocksGate()
    {
        var dataset = Dataset.Create("Support Bot Suite", "Policy checks").Value;
        var tc1 = dataset.AddTestCase("Cancel policy?", expectedContext: "Cancel free up to 24h before pickup.").Value;
        var tc2 = dataset.AddTestCase("Min age?", expectedContext: "Minimum age is 21.").Value;
        var tc3 = dataset.AddTestCase("Invoice?", expectedContext: "Invoices in app.").Value;

        var baseline = EvalRun.Create(dataset.Id, "gemini-3.5-flash-lite", "v1.0.0", "Base prompt").Value;
        baseline.Complete([
            new EvalCaseResult(baseline.Id, tc1.Id, "{\"answer\":\"24h\"}", true, 400, 100, 20, 0.0001m, "[]"),
            new EvalCaseResult(baseline.Id, tc2.Id, "{\"answer\":\"18\"}", false, 500, 100, 20, 0.0001m, "[]"),
            new EvalCaseResult(baseline.Id, tc3.Id, "{\"answer\":\"app\"}", true, 450, 100, 20, 0.0001m, "[]")
        ]);

        var candidate = EvalRun.Create(dataset.Id, "gemini-3.5-flash-lite", "v2.0.0", "Candidate prompt").Value;
        candidate.Complete([
            new EvalCaseResult(candidate.Id, tc1.Id, "{\"answer\":\"7 days\"}", false, 900, 150, 30, 0.0002m, "[]"),
            new EvalCaseResult(candidate.Id, tc2.Id, "{\"answer\":\"21\"}", true, 600, 150, 30, 0.0002m, "[]"),
            new EvalCaseResult(candidate.Id, tc3.Id, "{\"answer\":\"app\"}", true, 550, 150, 30, 0.0002m, "[]")
        ]);

        var service = new RunComparisonService(
            new InMemoryEvalRunRepository(baseline, candidate),
            new InMemoryDatasetRepository(dataset));

        var result = await service.CompareRunsAsync(
            baseline.Id,
            candidate.Id,
            new ReleaseGatePolicy(
                MaxPassRateDrop: 0.05,
                MaxRegressions: 0,
                MaxP95LatencyIncreasePct: 25,
                MaxCostIncreasePct: 50));

        Assert.True(result.IsSuccess);
        var diff = result.Value;

        Assert.Equal(3, diff.TotalCasesCompared);
        Assert.Equal(1, diff.RegressionsCount);
        Assert.Equal(1, diff.ImprovementsCount);
        Assert.Equal(1, diff.UnchangedPassCount);
        Assert.Equal(0, diff.UnchangedFailCount);
        Assert.Equal(0.0, diff.PassRateDelta);
        Assert.Equal(400, diff.P95LatencyDeltaMs);
        Assert.Equal(0.0003m, diff.CostDeltaUsd);
        Assert.Equal(0.1000m, diff.BaselineProjectedCostPer1kUsd);
        Assert.Equal(0.2000m, diff.CandidateProjectedCostPer1kUsd);

        Assert.Single(diff.Regressions);
        Assert.Equal(tc1.Id, diff.Regressions[0].TestCaseId);
        Assert.Equal("Cancel policy?", diff.Regressions[0].Input);

        Assert.Single(diff.Improvements);
        Assert.Equal(tc2.Id, diff.Improvements[0].TestCaseId);

        Assert.False(diff.Gate.Passed);
        Assert.Equal(3, diff.Gate.Violations.Count); // regression + latency + cost
    }

    [Fact]
    public async Task CompareRunsAsync_PassesGate_WhenCandidateImprovesWithZeroRegressions()
    {
        var dataset = Dataset.Create("Support Bot Suite", "Policy checks").Value;
        var tc1 = dataset.AddTestCase("Cancel policy?", expectedContext: "24h").Value;
        var tc2 = dataset.AddTestCase("Min age?", expectedContext: "21").Value;

        var baseline = EvalRun.Create(dataset.Id, "fake-v1", "v1.0.0", "Base").Value;
        baseline.Complete([
            new EvalCaseResult(baseline.Id, tc1.Id, "bad", false, 200, 50, 10, 0.0001m, "[]"),
            new EvalCaseResult(baseline.Id, tc2.Id, "good", true, 220, 50, 10, 0.0001m, "[]")
        ]);

        var candidate = EvalRun.Create(dataset.Id, "fake-v1", "v1.1.0", "Improved").Value;
        candidate.Complete([
            new EvalCaseResult(candidate.Id, tc1.Id, "good", true, 210, 50, 10, 0.0001m, "[]"),
            new EvalCaseResult(candidate.Id, tc2.Id, "good", true, 220, 50, 10, 0.0001m, "[]")
        ]);

        var service = new RunComparisonService(
            new InMemoryEvalRunRepository(baseline, candidate),
            new InMemoryDatasetRepository(dataset));

        var result = await service.CompareRunsAsync(baseline.Id, candidate.Id);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Gate.Passed);
        Assert.Empty(result.Value.Gate.Violations);
        Assert.Equal(0.5, result.Value.PassRateDelta);
        Assert.Equal(1, result.Value.ImprovementsCount);
        Assert.Equal(0, result.Value.RegressionsCount);
    }

    [Fact]
    public async Task CompareRunsAsync_ReturnsValidationError_WhenRunsBelongToDifferentDatasets()
    {
        var dsA = Dataset.Create("Dataset A").Value;
        var dsB = Dataset.Create("Dataset B").Value;

        var runA = EvalRun.Create(dsA.Id, "fake-v1", "v1", "p").Value;
        var runB = EvalRun.Create(dsB.Id, "fake-v1", "v1", "p").Value;

        var service = new RunComparisonService(
            new InMemoryEvalRunRepository(runA, runB),
            new InMemoryDatasetRepository(dsA, dsB));

        var result = await service.CompareRunsAsync(runA.Id, runB.Id);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("RunComparison.DatasetMismatch", result.Error.Code);
    }

    [Fact]
    public async Task CompareRunsAsync_ReturnsValidationError_WhenComparingSameRun()
    {
        var id = Guid.NewGuid();
        var service = new RunComparisonService(new InMemoryEvalRunRepository(), new InMemoryDatasetRepository());

        var result = await service.CompareRunsAsync(id, id);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("RunComparison.SameRun", result.Error.Code);
    }

    [Fact]
    public async Task CompareRunsAsync_ReturnsNotFound_WhenCandidateDoesNotExist()
    {
        var ds = Dataset.Create("Dataset A").Value;
        var runA = EvalRun.Create(ds.Id, "fake-v1", "v1", "p").Value;

        var service = new RunComparisonService(
            new InMemoryEvalRunRepository(runA),
            new InMemoryDatasetRepository(ds));

        var result = await service.CompareRunsAsync(runA.Id, Guid.NewGuid());

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.NotFound, result.Error.Type);
    }

    [Fact]
    public async Task CompareRunsAsync_RejectsIncompleteOrFailedRuns()
    {
        var ds = Dataset.Create("Dataset A").Value;
        var completed = EvalRun.Create(ds.Id, "fake-v1", "v1", "p").Value;
        completed.Complete([]);
        var failed = EvalRun.Create(ds.Id, "fake-v1", "v2", "p").Value;
        failed.MarkFailed("Provider error");

        var service = new RunComparisonService(
            new InMemoryEvalRunRepository(completed, failed),
            new InMemoryDatasetRepository(ds));

        var result = await service.CompareRunsAsync(completed.Id, failed.Id);

        Assert.True(result.IsFailure);
        Assert.Equal("RunComparison.RunNotCompleted", result.Error.Code);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-0.1)]
    public async Task CompareRunsAsync_RejectsNonFiniteOrInvalidPolicy(double invalidDrop)
    {
        var service = new RunComparisonService(new InMemoryEvalRunRepository(), new InMemoryDatasetRepository());

        var result = await service.CompareRunsAsync(
            Guid.NewGuid(),
            Guid.NewGuid(),
            new ReleaseGatePolicy(MaxPassRateDrop: invalidDrop));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }

    [Fact]
    public async Task CompareRunsAsync_HandlesExactLatencyBoundaryAndZeroBaselineCost()
    {
        var ds = Dataset.Create("Suite").Value;
        var tc1 = ds.AddTestCase("Q1").Value;
        var tc2 = ds.AddTestCase("Q2").Value;

        var baseline = EvalRun.Create(ds.Id, "fake-v1", "v1", "p").Value;
        baseline.Complete([
            new EvalCaseResult(baseline.Id, tc1.Id, "ok", true, 1000, 10, 10, 0.0m, "[]")
        ]);

        var candidate = EvalRun.Create(ds.Id, "gemini-3.5-flash-lite", "v2", "p").Value;
        candidate.Complete([
            new EvalCaseResult(candidate.Id, tc1.Id, "ok", true, 1140, 10, 10, 0.005m, "[]"),
            new EvalCaseResult(candidate.Id, tc2.Id, "ok", true, 900, 10, 10, 0.005m, "[]")
        ]);

        var service = new RunComparisonService(
            new InMemoryEvalRunRepository(baseline, candidate),
            new InMemoryDatasetRepository(ds));

        var result = await service.CompareRunsAsync(
            baseline.Id,
            candidate.Id,
            new ReleaseGatePolicy(MaxP95LatencyIncreasePct: 14.0, MaxCostIncreasePct: 20m));

        Assert.True(result.IsSuccess);
        // 1000ms -> 1140ms is exact 14.0% increase (must NOT trigger latency violation)
        Assert.DoesNotContain(result.Value.Gate.Violations, v => v.Contains("latency", StringComparison.OrdinalIgnoreCase));
        // $0 -> $0.01 must trigger cost violation
        Assert.Contains(result.Value.Gate.Violations, v => v.Contains("cost", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, result.Value.AddedCount);
        Assert.Equal(0, result.Value.RemovedCount);
        Assert.Equal(
            result.Value.TotalCasesCompared,
            result.Value.RegressionsCount + result.Value.ImprovementsCount +
            result.Value.UnchangedPassCount + result.Value.UnchangedFailCount +
            result.Value.AddedCount + result.Value.RemovedCount);
    }

    private sealed class InMemoryDatasetRepository(params Dataset[] seed) : IDatasetRepository
    {
        private readonly List<Dataset> _items = [.. seed];
        public Task<Dataset?> GetByIdWithCasesAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(_items.FirstOrDefault(d => d.Id == id));
        public Task<TestCase?> GetTestCaseByIdAsync(Guid testCaseId, CancellationToken ct = default) =>
            Task.FromResult(_items.SelectMany(d => d.TestCases).FirstOrDefault(tc => tc.Id == testCaseId));
        public Task<IReadOnlyList<Dataset>> ListAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Dataset>>(_items);
        public Task AddAsync(Dataset dataset, CancellationToken ct = default)
        {
            _items.Add(dataset);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryEvalRunRepository(params EvalRun[] seed) : IEvalRunRepository
    {
        private readonly List<EvalRun> _items = [.. seed];
        public Task<EvalRun?> GetByIdWithResultsAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(_items.FirstOrDefault(r => r.Id == id));
        public Task<EvalRun?> GetForUpdateAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(_items.FirstOrDefault(r => r.Id == id));
        public Task<EvalCaseResult?> GetCaseResultByIdAsync(Guid caseResultId, CancellationToken ct = default) =>
            Task.FromResult(_items.SelectMany(r => r.Results).FirstOrDefault(c => c.Id == caseResultId));
        public Task<IReadOnlyList<EvalRun>> ListByDatasetAsync(Guid datasetId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<EvalRun>>(_items.Where(r => r.DatasetId == datasetId).ToList());
        public Task AddAsync(EvalRun evalRun, CancellationToken ct = default)
        {
            _items.Add(evalRun);
            return Task.CompletedTask;
        }
        public Task AddCaseResultsAsync(IEnumerable<EvalCaseResult> results, CancellationToken ct = default) =>
            Task.CompletedTask;
        public Task<bool> TryTransitionStatusAsync(Guid id, EvalRunStatus expectedStatus, EvalRunStatus newStatus, string? failureReason = null, DateTimeOffset? completedAt = null, CancellationToken ct = default) =>
            Task.FromResult(true);
        public Task<int> MarkOrphanedRunsAsFailedAsync(bool includePending, DateTimeOffset createdBeforeUtc, string reason, CancellationToken ct = default) =>
            Task.FromResult(0);
    }
}
