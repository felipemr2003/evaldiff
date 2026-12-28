using System.Diagnostics;
using System.Text.Json;
using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Providers;
using EvalDiff.Domain.Calibration;
using EvalDiff.Domain.Common;
using EvalDiff.Domain.Datasets;

namespace EvalDiff.Application.Calibration;

/// <summary>
/// Evaluates an LLM-as-a-Judge model against a human-labeled golden dataset using the exact
/// production LlmJudgeEvaluator, computing Cohen's Kappa inter-rater agreement and persisting audit runs.
/// </summary>
public sealed class CalibrationService(
    IJudgeCalibrationRunRepository calibrationRuns,
    IUnitOfWork unitOfWork,
    ILlmClientFactory llmClientFactory,
    IEnumerable<IEvaluator> evaluators) : ICalibrationService
{
    private const int MaxCustomSamples = 100;
    private readonly IEvaluator _judgeEvaluator = evaluators.FirstOrDefault(e => e.Name == "LlmJudge")
        ?? throw new InvalidOperationException("LlmJudgeEvaluator must be registered in DI to run calibration.");

    public CalibrationDatasetDto GetGoldenDataset() => GoldenCalibrationDataset.GetDefault();

    public async Task<Result<JudgeCalibrationRunDto>> RunCalibrationAsync(
        RunCalibrationCommand command,
        int maxConcurrency = 5,
        CancellationToken cancellationToken = default)
    {
        var judgeModel = command.JudgeModel?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(judgeModel))
        {
            return Result.Failure<JudgeCalibrationRunDto>(
                Error.Validation("Calibration.EmptyJudgeModel", "JudgeModel is required."));
        }

        if (judgeModel.Length > 150)
        {
            return Result.Failure<JudgeCalibrationRunDto>(
                Error.Validation("Calibration.JudgeModelTooLong", "JudgeModel must not exceed 150 characters."));
        }

        if (!double.IsFinite(command.MinKappaThreshold) || command.MinKappaThreshold is < 0.0 or > 1.0)
        {
            return Result.Failure<JudgeCalibrationRunDto>(
                Error.Validation("Calibration.InvalidMinKappa", "MinKappaThreshold must be between 0.0 and 1.0."));
        }

        // Validate dataset name & samples BEFORE any LLM calls to prevent FinOps waste.
        var resolvedSamples = ResolveSamples(command);
        if (resolvedSamples.IsFailure)
        {
            return Result.Failure<JudgeCalibrationRunDto>(resolvedSamples.Error);
        }

        var (datasetName, samples) = resolvedSamples.Value;
        if (datasetName.Length > 150)
        {
            return Result.Failure<JudgeCalibrationRunDto>(
                Error.Validation("Calibration.DatasetNameTooLong", "DatasetName must not exceed 150 characters."));
        }

        var clientResult = llmClientFactory.Resolve(judgeModel);
        if (clientResult.IsFailure)
        {
            return Result.Failure<JudgeCalibrationRunDto>(clientResult.Error);
        }

        JudgeCalibrationRunDto dto;
        try
        {
            dto = await ExecuteCalibrationCoreAsync(
                _judgeEvaluator,
                datasetName,
                judgeModel,
                command.MinKappaThreshold,
                samples,
                maxConcurrency,
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return Result.Failure<JudgeCalibrationRunDto>(
                Error.Failure(
                    "Calibration.ExecutionFailed",
                    $"Judge calibration failed while calling model '{judgeModel}': {ex.GetType().Name}."));
        }

        var entityResult = JudgeCalibrationRun.Create(
            datasetName: dto.DatasetName,
            judgeModel: dto.JudgeModel,
            minKappaThreshold: dto.MinKappaThreshold,
            totalSamples: dto.TotalSamples,
            truePositives: dto.TruePositives,
            falsePositives: dto.FalsePositives,
            trueNegatives: dto.TrueNegatives,
            falseNegatives: dto.FalseNegatives,
            observedAgreement: dto.ObservedAgreement,
            expectedAgreement: dto.ExpectedAgreement,
            cohensKappa: dto.CohensKappa,
            precision: dto.Precision,
            recall: dto.Recall,
            f1Score: dto.F1Score,
            agreementBand: Enum.Parse<KappaAgreementBand>(dto.AgreementBand),
            isDegenerateDistribution: dto.IsDegenerateDistribution,
            passedCalibrationGate: dto.PassedCalibrationGate,
            totalCostUsd: dto.TotalCostUsd,
            p95LatencyMs: dto.P95LatencyMs,
            samplesJson: JsonSerializer.Serialize(dto.Samples));

        if (entityResult.IsFailure)
        {
            return Result.Failure<JudgeCalibrationRunDto>(entityResult.Error);
        }

        var entity = entityResult.Value;
        await calibrationRuns.AddAsync(entity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success(dto with { Id = entity.Id, CreatedAt = entity.CreatedAt });
    }

    public async Task<Result<JudgeCalibrationRunDto>> GetRunByIdAsync(
        Guid runId,
        CancellationToken cancellationToken = default)
    {
        var run = await calibrationRuns.GetByIdAsync(runId, cancellationToken);
        if (run is null)
        {
            return Result.Failure<JudgeCalibrationRunDto>(
                Error.NotFound("Calibration.NotFound", $"JudgeCalibrationRun '{runId}' was not found."));
        }

        return Result.Success(ToDto(run));
    }

    public async Task<PagedCalibrationRunsDto> ListRunsAsync(
        int limit = 20,
        int offset = 0,
        string? judgeModel = null,
        CancellationToken cancellationToken = default)
    {
        var clampedLimit = Math.Clamp(limit, 1, 100);
        var clampedOffset = Math.Max(0, offset);
        var (items, totalCount) = await calibrationRuns.ListSummariesAsync(
            clampedLimit,
            clampedOffset,
            judgeModel?.Trim(),
            cancellationToken);

        return new PagedCalibrationRunsDto(items, totalCount, clampedLimit, clampedOffset);
    }

    /// <summary>
    /// Stateless zero-DB calibration execution used by EvalDiff.Cli offline demos and unit tests.
    /// </summary>
    public static async Task<JudgeCalibrationRunDto> ExecuteInMemoryAsync(
        IEvaluator judgeEvaluator,
        string judgeModel,
        double minKappaThreshold = 0.70,
        IReadOnlyList<CalibrationGoldenSampleDto>? samples = null,
        int maxConcurrency = 5,
        CancellationToken cancellationToken = default)
    {
        var golden = GoldenCalibrationDataset.GetDefault();
        var activeSamples = samples ?? golden.Samples;
        return await ExecuteCalibrationCoreAsync(
            judgeEvaluator,
            golden.Name,
            judgeModel.Trim(),
            minKappaThreshold,
            activeSamples,
            maxConcurrency,
            cancellationToken);
    }

    private static async Task<JudgeCalibrationRunDto> ExecuteCalibrationCoreAsync(
        IEvaluator judgeEvaluator,
        string datasetName,
        string judgeModel,
        double minKappaThreshold,
        IReadOnlyList<CalibrationGoldenSampleDto> samples,
        int maxConcurrency,
        CancellationToken cancellationToken)
    {
        var syntheticDataset = Dataset.Create("CalibrationSynthetic", "Transient dataset for judge evaluation").Value;
        var context = new EvaluationContext(judgeModel);

        using var semaphore = new SemaphoreSlim(Math.Max(1, maxConcurrency));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Exception? firstFault = null;

        var tasks = samples.Select(async sample =>
        {
            await semaphore.WaitAsync(cts.Token);
            try
            {
                var tcResult = TestCase.Create(
                    syntheticDataset.Id,
                    sample.Input,
                    expectedOutput: null,
                    expectedContext: sample.ExpectedContext,
                    requireValidJson: false);
                if (tcResult.IsFailure)
                {
                    throw new InvalidOperationException(tcResult.Error.Message);
                }

                var sw = Stopwatch.StartNew();
                var verdict = await judgeEvaluator.EvaluateAsync(tcResult.Value, sample.ActualOutput, context, cts.Token);
                sw.Stop();

                var classification = (sample.HumanPassed, verdict.Passed) switch
                {
                    (true, true) => "TP",
                    (false, true) => "FP",
                    (false, false) => "TN",
                    (true, false) => "FN"
                };

                return new CalibrationSampleResultDto(
                    Code: sample.Code,
                    Category: sample.Category,
                    Input: sample.Input,
                    ExpectedContext: sample.ExpectedContext,
                    ActualOutput: sample.ActualOutput,
                    HumanPassed: sample.HumanPassed,
                    JudgePassed: verdict.Passed,
                    Agreed: sample.HumanPassed == verdict.Passed,
                    Classification: classification,
                    HumanRationale: sample.HumanRationale,
                    JudgeReason: verdict.Reason,
                    LatencyMs: sw.ElapsedMilliseconds,
                    InputTokens: verdict.InputTokens,
                    OutputTokens: verdict.OutputTokens,
                    CostUsd: verdict.CostUsd);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                if (ex is not OperationCanceledException || !cts.IsCancellationRequested)
                {
                    Interlocked.CompareExchange(ref firstFault, ex, null);
                }
                await cts.CancelAsync();
                throw;
            }
            finally
            {
                semaphore.Release();
            }
        });

        CalibrationSampleResultDto[] sampleResults;
        try
        {
            sampleResults = await Task.WhenAll(tasks);
        }
        catch when (firstFault is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstFault).Throw();
            throw;
        }

        var tp = sampleResults.Count(r => r.Classification == "TP");
        var fp = sampleResults.Count(r => r.Classification == "FP");
        var tn = sampleResults.Count(r => r.Classification == "TN");
        var fn = sampleResults.Count(r => r.Classification == "FN");

        var kappa = CohenKappaCalculator.Compute(tp, fp, tn, fn, minKappaThreshold);

        var totalCost = sampleResults.Sum(r => r.CostUsd);
        var sortedLatencies = sampleResults.Select(r => r.LatencyMs).OrderBy(x => x).ToArray();
        var p95Index = (int)Math.Ceiling(0.95 * sortedLatencies.Length) - 1;
        var p95Latency = sortedLatencies.Length > 0
            ? sortedLatencies[Math.Clamp(p95Index, 0, sortedLatencies.Length - 1)]
            : 0L;

        return new JudgeCalibrationRunDto(
            Id: Guid.NewGuid(),
            DatasetName: datasetName,
            JudgeModel: judgeModel,
            MinKappaThreshold: Math.Round(minKappaThreshold, 4),
            TotalSamples: kappa.TotalSamples,
            TruePositives: kappa.TruePositives,
            FalsePositives: kappa.FalsePositives,
            TrueNegatives: kappa.TrueNegatives,
            FalseNegatives: kappa.FalseNegatives,
            ObservedAgreement: kappa.ObservedAgreement,
            ExpectedAgreement: kappa.ExpectedAgreement,
            CohensKappa: kappa.CohensKappa,
            Precision: kappa.Precision,
            Recall: kappa.Recall,
            F1Score: kappa.F1Score,
            AgreementBand: kappa.AgreementBand.ToString(),
            IsDegenerateDistribution: kappa.IsDegenerateDistribution,
            PassedCalibrationGate: kappa.PassedCalibrationGate,
            WarningMessage: kappa.WarningMessage,
            TotalCostUsd: totalCost,
            P95LatencyMs: p95Latency,
            CreatedAt: DateTimeOffset.UtcNow,
            Samples: sampleResults);
    }

    private static Result<(string DatasetName, IReadOnlyList<CalibrationGoldenSampleDto> Samples)> ResolveSamples(
        RunCalibrationCommand command)
    {
        if (command.CustomSamples is null || command.CustomSamples.Count == 0)
        {
            var golden = GoldenCalibrationDataset.GetDefault();
            var name = string.IsNullOrWhiteSpace(command.DatasetName) ? golden.Name : command.DatasetName.Trim();
            return Result.Success((name, golden.Samples));
        }

        if (command.CustomSamples.Count is < 2 or > MaxCustomSamples)
        {
            return Result.Failure<(string, IReadOnlyList<CalibrationGoldenSampleDto>)>(
                Error.Validation(
                    "Calibration.InvalidSampleCount",
                    $"CustomSamples must contain between 2 and {MaxCustomSamples} items."));
        }

        if (command.CustomSamples.Any(s => s is null))
        {
            return Result.Failure<(string, IReadOnlyList<CalibrationGoldenSampleDto>)>(
                Error.Validation("Calibration.NullSample", "CustomSamples must not contain null entries."));
        }

        var hasPass = command.CustomSamples.Any(s => s.HumanPassed);
        var hasFail = command.CustomSamples.Any(s => !s.HumanPassed);
        if (!hasPass || !hasFail)
        {
            return Result.Failure<(string, IReadOnlyList<CalibrationGoldenSampleDto>)>(
                Error.Validation(
                    "Calibration.SingleClassDataset",
                    "Calibration dataset must include at least one HumanPassed=true and one HumanPassed=false sample to compute non-degenerate Cohen's Kappa."));
        }

        var normalized = new List<CalibrationGoldenSampleDto>(command.CustomSamples.Count);
        for (var i = 0; i < command.CustomSamples.Count; i++)
        {
            var item = command.CustomSamples[i];
            if (string.IsNullOrWhiteSpace(item.Input) || string.IsNullOrWhiteSpace(item.ExpectedContext))
            {
                return Result.Failure<(string, IReadOnlyList<CalibrationGoldenSampleDto>)>(
                    Error.Validation(
                        "Calibration.InvalidSample",
                        $"Sample #{i + 1} must provide non-empty Input and ExpectedContext."));
            }

            if (item.Input.Length > 16_000 ||
                item.ExpectedContext.Length > 16_000 ||
                (item.ActualOutput?.Length ?? 0) > 16_000 ||
                (item.Code?.Length ?? 0) > 64 ||
                (item.Category?.Length ?? 0) > 100 ||
                (item.HumanRationale?.Length ?? 0) > 2_000)
            {
                return Result.Failure<(string, IReadOnlyList<CalibrationGoldenSampleDto>)>(
                    Error.Validation(
                        "Calibration.SampleTooLarge",
                        $"Sample #{i + 1} exceeds maximum allowed field lengths."));
            }

            normalized.Add(new CalibrationGoldenSampleDto(
                Code: string.IsNullOrWhiteSpace(item.Code) ? $"CUSTOM-{i + 1:D2}" : item.Code.Trim(),
                Category: string.IsNullOrWhiteSpace(item.Category) ? "Custom" : item.Category.Trim(),
                Input: item.Input.Trim(),
                ExpectedContext: item.ExpectedContext.Trim(),
                ActualOutput: item.ActualOutput ?? string.Empty,
                HumanPassed: item.HumanPassed,
                HumanRationale: item.HumanRationale?.Trim() ?? string.Empty));
        }

        var customName = string.IsNullOrWhiteSpace(command.DatasetName)
            ? $"Custom Calibration Set ({normalized.Count} samples)"
            : command.DatasetName.Trim();

        return Result.Success<(string, IReadOnlyList<CalibrationGoldenSampleDto>)>((customName, normalized));
    }

    private static JudgeCalibrationRunDto ToDto(JudgeCalibrationRun run)
    {
        IReadOnlyList<CalibrationSampleResultDto> samples;
        try
        {
            samples = JsonSerializer.Deserialize<List<CalibrationSampleResultDto>>(run.SamplesJson) ?? [];
        }
        catch (JsonException)
        {
            samples = [];
        }

        string? warning = run.IsDegenerateDistribution
            ? "Degenerate marginal distribution (p_e = 1.0): labels collapsed to a single class."
            : (!run.PassedCalibrationGate && run.FalsePositives > 0
                ? $"Judge missed {run.FalsePositives} hallucination(s)/error(s) (False Positives), dropping Cohen's Kappa ({run.CohensKappa:F2}) below gate ({run.MinKappaThreshold:F2})."
                : null);

        return new JudgeCalibrationRunDto(
            run.Id,
            run.DatasetName,
            run.JudgeModel,
            run.MinKappaThreshold,
            run.TotalSamples,
            run.TruePositives,
            run.FalsePositives,
            run.TrueNegatives,
            run.FalseNegatives,
            run.ObservedAgreement,
            run.ExpectedAgreement,
            run.CohensKappa,
            run.Precision,
            run.Recall,
            run.F1Score,
            run.AgreementBand.ToString(),
            run.IsDegenerateDistribution,
            run.PassedCalibrationGate,
            warning,
            run.TotalCostUsd,
            run.P95LatencyMs,
            run.CreatedAt,
            samples);
    }
}
