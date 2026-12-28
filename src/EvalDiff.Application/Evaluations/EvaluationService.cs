using System.Diagnostics;
using System.Text.Json;
using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Application.Datasets;
using EvalDiff.Application.Providers;
using EvalDiff.Domain.Common;
using EvalDiff.Domain.Evaluations;
using Microsoft.Extensions.Options;

namespace EvalDiff.Application.Evaluations;

public sealed class EvaluationService(
    IDatasetRepository datasets,
    IEvalRunRepository evalRuns,
    IUnitOfWork unitOfWork,
    ILlmClientFactory llmClientFactory,
    IEnumerable<IEvaluator> evaluators,
    IOptions<EvalEngineOptions>? engineOptions = null) : IEvaluationService
{
    private readonly IReadOnlyList<IEvaluator> _evaluators = evaluators.ToList();
    private readonly int _maxTotalTrialsPerRun = engineOptions?.Value.MaxTotalTrialsPerRun ?? 250;

    public async Task<Result<EvalRunDto>> ExecuteRunAsync(
        TriggerEvalRunCommand command,
        int maxConcurrency = 5,
        CancellationToken cancellationToken = default)
    {
        var dataset = await datasets.GetByIdWithCasesAsync(command.DatasetId, cancellationToken);
        if (dataset is null)
        {
            return Result.Failure<EvalRunDto>(
                Error.NotFound("Dataset.NotFound", $"Dataset '{command.DatasetId}' was not found."));
        }

        if (dataset.TestCases.Count == 0)
        {
            return Result.Failure<EvalRunDto>(
                Error.Validation("Dataset.Empty", "Dataset must contain at least one test case."));
        }

        var modelName = command.ModelName?.Trim() ?? string.Empty;
        var trialsPerCase = command.TrialsPerCase;
        var temperature = command.Temperature ?? 0.0;

        var runResult = EvalRun.Create(
            command.DatasetId,
            modelName,
            command.PromptVersion,
            command.SystemPrompt,
            trialsPerCase,
            temperature);
        if (runResult.IsFailure)
        {
            return Result.Failure<EvalRunDto>(runResult.Error);
        }

        var totalScheduledTrials = (long)dataset.TestCases.Count * trialsPerCase;
        if (totalScheduledTrials > _maxTotalTrialsPerRun)
        {
            return Result.Failure<EvalRunDto>(
                Error.Validation(
                    "EvalRun.TrialBudgetExceeded",
                    $"Scheduled trials ({dataset.TestCases.Count} cases x {trialsPerCase} trials = {totalScheduledTrials}) exceed the synchronous run cap of {_maxTotalTrialsPerRun}."));
        }

        var clientResult = llmClientFactory.Resolve(modelName);
        if (clientResult.IsFailure)
        {
            return Result.Failure<EvalRunDto>(clientResult.Error);
        }

        var explicitJudgeModel = command.JudgeModel?.Trim();
        if (!string.IsNullOrWhiteSpace(explicitJudgeModel))
        {
            var judgeClientResult = llmClientFactory.Resolve(explicitJudgeModel);
            if (judgeClientResult.IsFailure)
            {
                return Result.Failure<EvalRunDto>(judgeClientResult.Error);
            }
        }

        var run = runResult.Value;
        run.MarkRunning();
        await evalRuns.AddAsync(run, cancellationToken);

        var llmClient = clientResult.Value;
        var evaluationContext = new EvaluationContext(explicitJudgeModel);
        using var semaphore = new SemaphoreSlim(Math.Max(1, maxConcurrency));
        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        EvalCaseResult[] results;
        Exception? firstFault = null;
        try
        {
            // Flatten (testCase, trialIndex) work items under the same bounded SemaphoreSlim
            var workItems = dataset.TestCases
                .SelectMany(tc => Enumerable.Range(1, trialsPerCase).Select(trialIdx => (TestCase: tc, TrialIndex: trialIdx)))
                .ToList();

            var trialTasks = workItems.Select(async item =>
            {
                await semaphore.WaitAsync(runCts.Token);
                try
                {
                    var trial = await ExecuteSingleTrialAsync(
                        llmClient,
                        modelName,
                        run.SystemPrompt,
                        run.Temperature,
                        item.TestCase,
                        item.TrialIndex,
                        evaluationContext,
                        runCts.Token);

                    return (item.TestCase.Id, Trial: trial);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    // Capture first real fault (including HttpClient timeouts) before sibling cancellation masks it.
                    if (ex is not OperationCanceledException || !runCts.IsCancellationRequested)
                    {
                        Interlocked.CompareExchange(ref firstFault, ex, null);
                    }
                    await runCts.CancelAsync();
                    throw;
                }
                finally
                {
                    semaphore.Release();
                }
            });

            var completedTrials = await Task.WhenAll(trialTasks);
            var trialsByCase = completedTrials
                .GroupBy(x => x.Id)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(x => x.Trial).OrderBy(t => t.TrialIndex).ToList());

            results = dataset.TestCases
                .Select(tc => AggregateCaseTrials(run.Id, tc.Id, trialsByCase[tc.Id]))
                .ToArray();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            var rootFault = firstFault ?? ex;
            var failureReason = rootFault.Message.Length > 500 ? rootFault.Message[..500] : rootFault.Message;
            run.MarkFailed(failureReason);
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
            return Result.Failure<EvalRunDto>(
                Error.Failure(
                    "EvalRun.ExecutionFailed",
                    "Evaluation run execution failed while calling the target LLM provider. Inspect server logs for details."));
        }

        run.Complete(results);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success(ToDto(run));
    }

    private async Task<EvalTrialResultDto> ExecuteSingleTrialAsync(
        ILlmClient llmClient,
        string modelName,
        string systemPrompt,
        double temperature,
        EvalDiff.Domain.Datasets.TestCase testCase,
        int trialIndex,
        EvaluationContext evaluationContext,
        CancellationToken cancellationToken)
    {
        var traceSteps = new List<EvalTraceStep>();
        var stepOrder = 1;

        traceSteps.Add(new EvalTraceStep(
            StepOrder: stepOrder++,
            StepType: "PromptPrepared",
            Name: trialIndex > 1 ? $"Prompt Assembly (Trial #{trialIndex})" : "System + User Prompt Assembly",
            Status: "Succeeded",
            DurationMs: 0,
            InputSummary: Summarize(testCase.Input, 200),
            OutputSummary: BuildPromptPrepSummary(systemPrompt, testCase)));

        var sw = Stopwatch.StartNew();
        var response = await llmClient.CompleteAsync(
            new LlmRequest(modelName, systemPrompt, testCase.Input, Temperature: temperature),
            cancellationToken);
        sw.Stop();

        traceSteps.Add(new EvalTraceStep(
            StepOrder: stepOrder++,
            StepType: "LlmGeneration",
            Name: $"{llmClient.ProviderName}:{modelName}",
            Status: response.BlockedBySafetyFilter ? "Blocked" : "Succeeded",
            DurationMs: sw.ElapsedMilliseconds,
            InputSummary: Summarize(testCase.Input, 180),
            OutputSummary: response.BlockedBySafetyFilter
                ? $"Blocked by safety filter ({response.BlockReason ?? "SAFETY"})"
                : Summarize(response.Text, 240),
            InputTokens: response.InputTokens,
            OutputTokens: response.OutputTokens,
            CostUsd: response.CostUsd));

        var verdicts = new List<EvalVerdict>();
        foreach (var evaluator in _evaluators.Where(e => e.CanEvaluate(testCase)))
        {
            var evalSw = Stopwatch.StartNew();
            var verdict = await evaluator.EvaluateAsync(
                testCase,
                response.Text,
                evaluationContext,
                cancellationToken);
            evalSw.Stop();

            verdicts.Add(verdict);
            traceSteps.Add(new EvalTraceStep(
                StepOrder: stepOrder++,
                StepType: "Evaluator",
                Name: verdict.EvaluatorName,
                Status: verdict.Passed ? "Succeeded" : "Failed",
                DurationMs: evalSw.ElapsedMilliseconds,
                InputSummary: ResolveEvaluatorTraceInput(evaluator.Name, testCase),
                OutputSummary: Summarize(verdict.Reason, 240),
                InputTokens: verdict.InputTokens,
                OutputTokens: verdict.OutputTokens,
                CostUsd: verdict.CostUsd));
        }

        var passed = verdicts.Count == 0 || verdicts.All(v => v.Passed);
        var totalInputTokens = response.InputTokens + verdicts.Sum(v => v.InputTokens);
        var totalOutputTokens = response.OutputTokens + verdicts.Sum(v => v.OutputTokens);
        var totalCostUsd = response.CostUsd + verdicts.Sum(v => v.CostUsd);

        return new EvalTrialResultDto(
            TrialIndex: trialIndex,
            Passed: passed,
            ActualOutput: response.Text,
            LatencyMs: sw.ElapsedMilliseconds,
            InputTokens: totalInputTokens,
            OutputTokens: totalOutputTokens,
            CostUsd: totalCostUsd,
            Verdicts: verdicts,
            Trace: traceSteps);
    }

    private static EvalCaseResult AggregateCaseTrials(
        Guid evalRunId,
        Guid testCaseId,
        IReadOnlyList<EvalTrialResultDto> trials)
    {
        var trialCount = trials.Count;
        var passedTrials = trials.Count(t => t.Passed);
        var allPassed = passedTrials == trialCount;

        // Surface the first failing trial so Trace Inspector & Data Flywheel immediately inspect the defect on flaky cases.
        var representative = trials.FirstOrDefault(t => !t.Passed) ?? trials[0];

        // Mean single-trial latency keeps P95 comparable across k=1 and k>1; tokens & cost are exact sums across all trials.
        var meanLatencyMs = (long)Math.Round(trials.Average(t => (double)t.LatencyMs), MidpointRounding.AwayFromZero);
        var totalInputTokens = trials.Sum(t => t.InputTokens);
        var totalOutputTokens = trials.Sum(t => t.OutputTokens);
        var totalCostUsd = trials.Sum(t => t.CostUsd);

        return new EvalCaseResult(
            evalRunId: evalRunId,
            testCaseId: testCaseId,
            actualOutput: representative.ActualOutput,
            passed: allPassed,
            latencyMs: meanLatencyMs,
            inputTokens: totalInputTokens,
            outputTokens: totalOutputTokens,
            costUsd: totalCostUsd,
            verdictsJson: JsonSerializer.Serialize(representative.Verdicts),
            traceJson: JsonSerializer.Serialize(representative.Trace),
            trialCount: trialCount,
            passedTrials: passedTrials,
            trialsJson: trialCount > 1 ? JsonSerializer.Serialize(trials) : "[]");
    }

    public async Task<Result<EvalRunDto>> GetRunByIdAsync(
        Guid runId,
        CancellationToken cancellationToken = default)
    {
        var run = await evalRuns.GetByIdWithResultsAsync(runId, cancellationToken);
        if (run is null)
        {
            return Result.Failure<EvalRunDto>(
                Error.NotFound("EvalRun.NotFound", $"EvalRun '{runId}' was not found."));
        }

        return Result.Success(ToDto(run));
    }

    public async Task<IReadOnlyList<EvalRunSummaryDto>> ListByDatasetAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default)
    {
        var runs = await evalRuns.ListByDatasetAsync(datasetId, cancellationToken);
        return runs
            .Select(r => new EvalRunSummaryDto(
                r.Id,
                r.DatasetId,
                r.ModelName,
                r.PromptVersion,
                r.Status.ToString(),
                r.PassRate,
                r.TotalCostUsd,
                r.P95LatencyMs,
                r.CreatedAt,
                r.CompletedAt,
                r.TrialsPerCase,
                r.Temperature,
                r.PassAtKRate,
                r.PassAllKRate,
                r.FlakyCaseCount))
            .ToList();
    }

    private static EvalRunDto ToDto(EvalRun run) =>
        new(
            run.Id,
            run.DatasetId,
            run.ModelName,
            run.PromptVersion,
            run.Status.ToString(),
            run.PassRate,
            run.TotalCostUsd,
            run.P95LatencyMs,
            run.CreatedAt,
            run.CompletedAt,
            run.Results.Select(r => new EvalCaseResultDto(
                r.Id,
                r.TestCaseId,
                r.ActualOutput,
                r.Passed,
                r.LatencyMs,
                r.InputTokens,
                r.OutputTokens,
                r.CostUsd,
                r.VerdictsJson,
                r.TraceJson,
                r.TrialCount,
                r.PassedTrials,
                r.TrialPassRate,
                r.IsFlaky,
                r.TrialsJson)).ToList(),
            run.TrialsPerCase,
            run.Temperature,
            run.PassAtKRate,
            run.PassAllKRate,
            run.FlakyCaseCount);

    private static string ResolveEvaluatorTraceInput(string evaluatorName, EvalDiff.Domain.Datasets.TestCase testCase) =>
        evaluatorName switch
        {
            "LlmJudge" => Summarize(testCase.ExpectedContext ?? string.Empty, 180),
            "ContainsExpected" => Summarize(testCase.ExpectedOutput ?? string.Empty, 120),
            "ValidJson" => "RequireValidJson = true",
            _ => Summarize(testCase.ExpectedOutput ?? testCase.ExpectedContext ?? evaluatorName, 120)
        };

    private static string BuildPromptPrepSummary(string? systemPrompt, EvalDiff.Domain.Datasets.TestCase testCase)
    {
        var flags = new List<string> { $"SystemPrompt ({systemPrompt?.Length ?? 0} chars)" };
        if (testCase.RequireValidJson) flags.Add("ValidJson");
        if (!string.IsNullOrWhiteSpace(testCase.ExpectedOutput)) flags.Add("ExpectedOutput");
        if (!string.IsNullOrWhiteSpace(testCase.ExpectedContext)) flags.Add("ExpectedContext/LlmJudge");
        return string.Join(" · ", flags);
    }

    private static string Summarize(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var trimmed = value.Trim();
        return trimmed.Length <= maxLen ? trimmed : $"{trimmed[..maxLen]}...";
    }
}
