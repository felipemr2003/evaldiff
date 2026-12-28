using System.Diagnostics;
using System.Text.Json;
using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Application.Datasets;
using EvalDiff.Application.Providers;
using EvalDiff.Domain.Common;
using EvalDiff.Domain.Datasets;
using EvalDiff.Domain.Evaluations;
using Microsoft.Extensions.Options;

namespace EvalDiff.Application.Evaluations;

public sealed class EvaluationService(
    IDatasetRepository datasets,
    IEvalRunRepository evalRuns,
    IUnitOfWork unitOfWork,
    ILlmClientFactory llmClientFactory,
    IEnumerable<IEvaluator> evaluators,
    IOptions<EvalEngineOptions>? engineOptions = null,
    IEvalJobQueue? jobQueue = null,
    IEvalRunCancellationRegistry? cancellationRegistry = null) : IEvaluationService
{
    private readonly IReadOnlyList<IEvaluator> _evaluators = evaluators.ToList();
    private readonly EvalEngineOptions _options = engineOptions?.Value ?? new EvalEngineOptions();

    public async Task<Result<EvalRunDto>> ExecuteRunAsync(
        TriggerEvalRunCommand command,
        int maxConcurrency = 5,
        CancellationToken cancellationToken = default)
    {
        var prep = await ValidateAndPrepareAsync(command, _options.MaxTotalTrialsPerRun, cancellationToken);
        if (prep.IsFailure)
        {
            return Result.Failure<EvalRunDto>(prep.Error);
        }

        var (dataset, run, llmClient, modelName, explicitJudgeModel) = prep.Value;
        run.MarkRunning();
        await evalRuns.AddAsync(run, cancellationToken);

        return await ExecuteTrialsAndFinalizeAsync(
            run,
            dataset,
            llmClient,
            modelName,
            explicitJudgeModel,
            maxConcurrency,
            isPersistedRun: false,
            cancellationToken);
    }

    public async Task<Result<EvalRunDto>> EnqueueRunAsync(
        TriggerEvalRunCommand command,
        CancellationToken cancellationToken = default)
    {
        if (jobQueue is null)
        {
            return Result.Failure<EvalRunDto>(
                Error.Failure("EvalQueue.Unavailable", "Asynchronous evaluation queue is not configured."));
        }

        var prep = await ValidateAndPrepareAsync(command, _options.MaxTotalTrialsPerAsyncRun, cancellationToken);
        if (prep.IsFailure)
        {
            return Result.Failure<EvalRunDto>(prep.Error);
        }

        var (_, run, _, _, _) = prep.Value;

        // Persist Pending run strictly BEFORE enqueueing so workers never dequeue an uncommitted RunId.
        await evalRuns.AddAsync(run, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        bool enqueued;
        try
        {
            enqueued = await jobQueue.TryEnqueueAsync(
                new EvalRunJob(run.Id, command, _options.MaxConcurrency),
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            run.TryMarkCancelled("Client disconnected before run could be enqueued.");
            await SaveTerminalStateAsync();
            throw;
        }

        if (!enqueued)
        {
            run.MarkFailed("Evaluation queue is at capacity. Retry shortly.");
            await SaveTerminalStateAsync();
            return Result.Failure<EvalRunDto>(
                Error.Conflict("EvalQueue.CapacityReached", "Evaluation worker queue is currently at capacity. Please retry shortly."));
        }

        return Result.Success(ToDto(run));
    }

    public async Task<Result<EvalRunDto>> ExecutePersistedRunAsync(
        Guid runId,
        TriggerEvalRunCommand command,
        int maxConcurrency = 5,
        CancellationToken cancellationToken = default)
    {
        // Atomic conditional DB transition Pending -> Running eliminates TOCTOU race with CancelRunAsync.
        var transitioned = await evalRuns.TryTransitionStatusAsync(
            runId,
            EvalRunStatus.Pending,
            EvalRunStatus.Running,
            cancellationToken: cancellationToken);

        var run = await evalRuns.GetForUpdateAsync(runId, cancellationToken);
        if (run is null)
        {
            return Result.Failure<EvalRunDto>(
                Error.NotFound("EvalRun.NotFound", $"EvalRun '{runId}' was not found."));
        }

        if (!transitioned)
        {
            // Already cancelled/completed/running by another path; return current state without invoking LLMs.
            return Result.Success(ToDto(run));
        }

        var dataset = await datasets.GetByIdWithCasesAsync(run.DatasetId, cancellationToken);
        if (dataset is null || dataset.TestCases.Count == 0)
        {
            run.MarkFailed("Dataset was deleted or has no test cases.");
            await SaveTerminalStateAsync();
            return Result.Failure<EvalRunDto>(Error.NotFound("Dataset.NotFound", "Dataset is no longer available."));
        }

        var clientResult = llmClientFactory.Resolve(run.ModelName);
        if (clientResult.IsFailure)
        {
            run.MarkFailed(clientResult.Error.Message);
            await SaveTerminalStateAsync();
            return Result.Failure<EvalRunDto>(clientResult.Error);
        }

        var explicitJudgeModel = command.JudgeModel?.Trim();
        if (!string.IsNullOrWhiteSpace(explicitJudgeModel))
        {
            var judgeClientResult = llmClientFactory.Resolve(explicitJudgeModel);
            if (judgeClientResult.IsFailure)
            {
                run.MarkFailed(judgeClientResult.Error.Message);
                await SaveTerminalStateAsync();
                return Result.Failure<EvalRunDto>(judgeClientResult.Error);
            }
        }

        return await ExecuteTrialsAndFinalizeAsync(
            run,
            dataset,
            clientResult.Value,
            run.ModelName,
            explicitJudgeModel,
            maxConcurrency,
            isPersistedRun: true,
            cancellationToken);
    }

    public async Task<Result<EvalRunDto>> CancelRunAsync(
        Guid runId,
        CancellationToken cancellationToken = default)
    {
        var run = await evalRuns.GetByIdWithResultsAsync(runId, cancellationToken);
        if (run is null)
        {
            return Result.Failure<EvalRunDto>(
                Error.NotFound("EvalRun.NotFound", $"EvalRun '{runId}' was not found."));
        }

        if (run.Status == EvalRunStatus.Cancelled)
        {
            return Result.Success(ToDto(run));
        }

        if (run.Status is EvalRunStatus.Completed or EvalRunStatus.Failed)
        {
            return Result.Failure<EvalRunDto>(
                Error.Conflict(
                    "EvalRun.AlreadyTerminal",
                    $"EvalRun '{runId}' is already in terminal status '{run.Status}' and cannot be cancelled."));
        }

        if (run.Status == EvalRunStatus.Pending)
        {
            var cancelledPending = await evalRuns.TryTransitionStatusAsync(
                runId,
                EvalRunStatus.Pending,
                EvalRunStatus.Cancelled,
                "Cancelled before execution started.",
                DateTimeOffset.UtcNow,
                cancellationToken);

            cancellationRegistry?.TryCancel(runId);

            if (cancelledPending)
            {
                var updated = await evalRuns.GetByIdWithResultsAsync(runId, cancellationToken);
                return Result.Success(ToDto(updated ?? run));
            }

            // Narrow race: worker transitioned Pending -> Running just before our update. Fall through to Running handling.
            run = await evalRuns.GetByIdWithResultsAsync(runId, cancellationToken) ?? run;
            if (run.Status is EvalRunStatus.Completed or EvalRunStatus.Failed)
            {
                return Result.Failure<EvalRunDto>(
                    Error.Conflict(
                        "EvalRun.AlreadyTerminal",
                        $"EvalRun '{runId}' finished with status '{run.Status}' before cancellation could be applied."));
            }
            if (run.Status == EvalRunStatus.Cancelled)
            {
                return Result.Success(ToDto(run));
            }
        }

        // Running: signal active worker (single-writer transitions DB to Cancelled).
        var signalled = cancellationRegistry?.TryCancel(runId) ?? false;
        if (!signalled)
        {
            // Conditional atomic fallback ONLY if still Running in DB (never overwrites Completed/Failed!).
            var cancelledOrphan = await evalRuns.TryTransitionStatusAsync(
                runId,
                EvalRunStatus.Running,
                EvalRunStatus.Cancelled,
                "Cancelled by user request.",
                DateTimeOffset.UtcNow,
                cancellationToken);

            var latest = await evalRuns.GetByIdWithResultsAsync(runId, cancellationToken) ?? run;
            if (!cancelledOrphan && latest.Status is EvalRunStatus.Completed or EvalRunStatus.Failed)
            {
                return Result.Failure<EvalRunDto>(
                    Error.Conflict(
                        "EvalRun.AlreadyTerminal",
                        $"EvalRun '{runId}' finished with status '{latest.Status}' before cancellation could be applied."));
            }

            return Result.Success(ToDto(latest));
        }

        return Result.Success(ToDto(run));
    }

    private async Task<Result<(Dataset Dataset, EvalRun Run, ILlmClient Client, string ModelName, string? JudgeModel)>> ValidateAndPrepareAsync(
        TriggerEvalRunCommand command,
        int maxTotalTrials,
        CancellationToken cancellationToken)
    {
        var dataset = await datasets.GetByIdWithCasesAsync(command.DatasetId, cancellationToken);
        if (dataset is null)
        {
            return Result.Failure<(Dataset, EvalRun, ILlmClient, string, string?)>(
                Error.NotFound("Dataset.NotFound", $"Dataset '{command.DatasetId}' was not found."));
        }

        if (dataset.TestCases.Count == 0)
        {
            return Result.Failure<(Dataset, EvalRun, ILlmClient, string, string?)>(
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
            return Result.Failure<(Dataset, EvalRun, ILlmClient, string, string?)>(runResult.Error);
        }

        var totalScheduledTrials = (long)dataset.TestCases.Count * trialsPerCase;
        if (totalScheduledTrials > maxTotalTrials)
        {
            return Result.Failure<(Dataset, EvalRun, ILlmClient, string, string?)>(
                Error.Validation(
                    "EvalRun.TrialBudgetExceeded",
                    $"Scheduled trials ({dataset.TestCases.Count} cases x {trialsPerCase} trials = {totalScheduledTrials}) exceed the run cap of {maxTotalTrials}."));
        }

        var clientResult = llmClientFactory.Resolve(modelName);
        if (clientResult.IsFailure)
        {
            return Result.Failure<(Dataset, EvalRun, ILlmClient, string, string?)>(clientResult.Error);
        }

        var explicitJudgeModel = command.JudgeModel?.Trim();
        if (!string.IsNullOrWhiteSpace(explicitJudgeModel))
        {
            var judgeClientResult = llmClientFactory.Resolve(explicitJudgeModel);
            if (judgeClientResult.IsFailure)
            {
                return Result.Failure<(Dataset, EvalRun, ILlmClient, string, string?)>(judgeClientResult.Error);
            }
        }

        return Result.Success((dataset, runResult.Value, clientResult.Value, modelName, explicitJudgeModel));
    }

    private async Task<Result<EvalRunDto>> ExecuteTrialsAndFinalizeAsync(
        EvalRun run,
        Dataset dataset,
        ILlmClient llmClient,
        string modelName,
        string? explicitJudgeModel,
        int maxConcurrency,
        bool isPersistedRun,
        CancellationToken cancellationToken)
    {
        var evaluationContext = new EvaluationContext(explicitJudgeModel);
        using var semaphore = new SemaphoreSlim(Math.Max(1, maxConcurrency));
        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        EvalCaseResult[] results;
        Exception? firstFault = null;
        try
        {
            var workItems = dataset.TestCases
                .SelectMany(tc => Enumerable.Range(1, run.TrialsPerCase).Select(trialIdx => (TestCase: tc, TrialIndex: trialIdx)))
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

            // Prevent a cancelled run from transitioning to Completed right after Task.WhenAll finishes.
            cancellationToken.ThrowIfCancellationRequested();

            var trialsByCase = completedTrials
                .GroupBy(x => x.Id)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(x => x.Trial).OrderBy(t => t.TrialIndex).ToList());

            results = dataset.TestCases
                .Select(tc => AggregateCaseTrials(run.Id, tc.Id, trialsByCase[tc.Id]))
                .ToArray();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (isPersistedRun)
            {
                var userCancelled = cancellationRegistry?.IsCancellationRequested(run.Id) ?? false;
                if (userCancelled)
                {
                    run.TryMarkCancelled("Cancelled by user request.");
                }
                else
                {
                    run.MarkFailed("Worker shut down before evaluation completed.");
                }

                await SaveTerminalStateAsync();
                return Result.Success(ToDto(run));
            }

            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            var rootFault = firstFault ?? ex;
            var safeFailureReason = rootFault is HttpRequestException httpEx && httpEx.StatusCode is not null
                ? $"LLM provider request failed with HTTP {(int)httpEx.StatusCode}."
                : $"Evaluation execution failed ({rootFault.GetType().Name}).";
            run.MarkFailed(safeFailureReason);
            await SaveTerminalStateAsync();
            return Result.Failure<EvalRunDto>(
                Error.Failure(
                    "EvalRun.ExecutionFailed",
                    "Evaluation run execution failed while calling the target LLM provider. Inspect server logs for details."));
        }

        if (isPersistedRun)
        {
            // Explicitly mark child EvalCaseResults as Added before Complete() (ValueGeneratedNever GUIDs).
            await evalRuns.AddCaseResultsAsync(results, cancellationToken);
        }

        run.Complete(results);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success(ToDto(run));
    }

    private async Task SaveTerminalStateAsync()
    {
        using var saveCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await unitOfWork.SaveChangesAsync(saveCts.Token);
    }

    private async Task<EvalTrialResultDto> ExecuteSingleTrialAsync(
        ILlmClient llmClient,
        string modelName,
        string systemPrompt,
        double temperature,
        TestCase testCase,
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

        var representative = trials.FirstOrDefault(t => !t.Passed) ?? trials[0];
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
                r.FlakyCaseCount,
                r.FailureReason))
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
            run.FlakyCaseCount,
            run.FailureReason);

    private static string ResolveEvaluatorTraceInput(string evaluatorName, TestCase testCase) =>
        evaluatorName switch
        {
            "LlmJudge" => Summarize(testCase.ExpectedContext ?? string.Empty, 180),
            "SemanticSimilarity" => Summarize(testCase.ExpectedContext ?? string.Empty, 180),
            "ContainsExpected" => Summarize(testCase.ExpectedOutput ?? string.Empty, 120),
            "ValidJson" => "RequireValidJson = true",
            _ => Summarize(testCase.ExpectedOutput ?? testCase.ExpectedContext ?? evaluatorName, 120)
        };

    private static string BuildPromptPrepSummary(string? systemPrompt, TestCase testCase)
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
