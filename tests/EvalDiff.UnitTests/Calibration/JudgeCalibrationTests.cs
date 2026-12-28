using EvalDiff.Application.Calibration;
using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Evaluations.Evaluators;
using EvalDiff.Domain.Calibration;
using EvalDiff.Infrastructure.Providers;
using Microsoft.Extensions.Options;

namespace EvalDiff.UnitTests.Calibration;

public sealed class JudgeCalibrationTests
{
    [Fact]
    public void CohenKappaCalculator_ComputesExactKappaForPerfectChanceAndInverseAgreement()
    {
        var perfect = CohenKappaCalculator.Compute(truePositives: 6, falsePositives: 0, trueNegatives: 6, falseNegatives: 0, minKappaThreshold: 0.70);
        Assert.Equal(1.0, perfect.CohensKappa);
        Assert.Equal(1.0, perfect.ObservedAgreement);
        Assert.Equal(0.5, perfect.ExpectedAgreement);
        Assert.Equal(1.0, perfect.Precision);
        Assert.Equal(1.0, perfect.Recall);
        Assert.Equal(1.0, perfect.F1Score);
        Assert.Equal(KappaAgreementBand.AlmostPerfect, perfect.AgreementBand);
        Assert.True(perfect.PassedCalibrationGate);

        var chance = CohenKappaCalculator.Compute(truePositives: 3, falsePositives: 3, trueNegatives: 3, falseNegatives: 3, minKappaThreshold: 0.70);
        Assert.Equal(0.0, chance.CohensKappa);
        Assert.Equal(KappaAgreementBand.Slight, chance.AgreementBand);
        Assert.False(chance.PassedCalibrationGate);

        var inverse = CohenKappaCalculator.Compute(truePositives: 0, falsePositives: 6, trueNegatives: 0, falseNegatives: 6, minKappaThreshold: 0.70);
        Assert.Equal(-1.0, inverse.CohensKappa);
        Assert.Equal(KappaAgreementBand.Poor, inverse.AgreementBand);
        Assert.False(inverse.PassedCalibrationGate);
    }

    [Fact]
    public void CohenKappaCalculator_HandlesDegenerateDistribution_FailClosedWithoutNaN()
    {
        // All human labels = PASS AND all judge labels = PASS -> p_e = 1.0 -> 0/0 hazard
        var degenerate = CohenKappaCalculator.Compute(truePositives: 10, falsePositives: 0, trueNegatives: 0, falseNegatives: 0);

        Assert.True(degenerate.IsDegenerateDistribution);
        Assert.True(double.IsFinite(degenerate.CohensKappa));
        Assert.Equal(KappaAgreementBand.Degenerate, degenerate.AgreementBand);
        Assert.False(degenerate.PassedCalibrationGate);
        Assert.NotNull(degenerate.WarningMessage);
    }

    [Fact]
    public void GoldenCalibrationDataset_IsBalancedSixPassSixFail()
    {
        var golden = GoldenCalibrationDataset.GetDefault();
        Assert.Equal(12, golden.TotalSamples);
        Assert.Equal(6, golden.HumanPassCount);
        Assert.Equal(6, golden.HumanFailCount);
        Assert.Equal(12, golden.Samples.Count);
    }

    [Fact]
    public async Task CalibrationService_CalibratedFakeJudgePasses_AndBiasedFakeJudgeFailsGate()
    {
        var fakeClient = new FakeLlmClient();
        var factory = new LlmClientFactory([fakeClient]);
        var judgeEvaluator = new LlmJudgeEvaluator(
            factory,
            Options.Create(new LlmJudgeOptions { Enabled = true, JudgeModel = "fake-judge" }));

        var calibrated = await CalibrationService.ExecuteInMemoryAsync(judgeEvaluator, "fake-judge", minKappaThreshold: 0.70);
        Assert.True(calibrated.PassedCalibrationGate);
        Assert.True(calibrated.CohensKappa >= 0.80);
        Assert.Equal(0, calibrated.FalsePositives);

        var biased = await CalibrationService.ExecuteInMemoryAsync(judgeEvaluator, "fake-judge-biased", minKappaThreshold: 0.70);
        Assert.False(biased.PassedCalibrationGate);
        Assert.True(biased.FalsePositives >= 4);
        Assert.True(biased.CohensKappa < 0.40);
        Assert.NotNull(biased.WarningMessage);
    }

    [Fact]
    public async Task CalibrationService_RejectsSingleClassCustomDataset_AndPersistsValidRun()
    {
        var fakeClient = new FakeLlmClient();
        var factory = new LlmClientFactory([fakeClient]);
        var judgeEvaluator = new LlmJudgeEvaluator(
            factory,
            Options.Create(new LlmJudgeOptions { Enabled = true, JudgeModel = "fake-judge" }));
        var repo = new InMemoryCalibrationRepo();
        var service = new CalibrationService(repo, new NoOpUnitOfWork(), factory, [judgeEvaluator]);

        // Null element in CustomSamples must return Validation error, never NullReferenceException
        var nullSample = await service.RunCalibrationAsync(new RunCalibrationCommand(
            JudgeModel: "fake-judge",
            CustomSamples:
            [
                null!,
                new("Q2", "Context 2", "{\"answer\":\"Context 2\"}", HumanPassed: false)
            ]));
        Assert.True(nullSample.IsFailure);
        Assert.Equal("Calibration.NullSample", nullSample.Error.Code);

        // Single-class custom dataset must fail validation
        var singleClass = await service.RunCalibrationAsync(new RunCalibrationCommand(
            JudgeModel: "fake-judge",
            CustomSamples:
            [
                new("Q1", "Context 1", "{\"answer\":\"Context 1\"}", HumanPassed: true),
                new("Q2", "Context 2", "{\"answer\":\"Context 2\"}", HumanPassed: true)
            ]));

        Assert.True(singleClass.IsFailure);
        Assert.Equal("Calibration.SingleClassDataset", singleClass.Error.Code);

        // Valid run persists to repository
        var valid = await service.RunCalibrationAsync(new RunCalibrationCommand("fake-judge", MinKappaThreshold: 0.70));
        Assert.True(valid.IsSuccess);
        Assert.Single(repo.SavedRuns);
        Assert.Equal(valid.Value.Id, repo.SavedRuns[0].Id);
    }

    private sealed class InMemoryCalibrationRepo : IJudgeCalibrationRunRepository
    {
        public List<JudgeCalibrationRun> SavedRuns { get; } = [];

        public Task AddAsync(JudgeCalibrationRun run, CancellationToken ct = default)
        {
            SavedRuns.Add(run);
            return Task.CompletedTask;
        }

        public Task<JudgeCalibrationRun?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(SavedRuns.FirstOrDefault(r => r.Id == id));

        public Task<(IReadOnlyList<JudgeCalibrationRunSummaryDto> Items, int TotalCount)> ListSummariesAsync(
            int limit, int offset, string? judgeModel = null, CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<JudgeCalibrationRunSummaryDto>, int)>(([], SavedRuns.Count));
    }

    private sealed class NoOpUnitOfWork : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(1);
    }
}
