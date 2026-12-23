using System.Diagnostics;
using System.Text.Json;
using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Application.Datasets;
using EvalDiff.Application.Providers;
using EvalDiff.Domain.Common;
using EvalDiff.Domain.Evaluations;

namespace EvalDiff.Application.Evaluations;

public sealed class EvaluationService(
    IDatasetRepository datasets,
    IEvalRunRepository evalRuns,
    IUnitOfWork unitOfWork,
    ILlmClientFactory llmClientFactory,
    IEnumerable<IEvaluator> evaluators) : IEvaluationService
{
    private readonly IReadOnlyList<IEvaluator> _evaluators = evaluators.ToList();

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

        var clientResult = llmClientFactory.Resolve(command.ModelName);
        if (clientResult.IsFailure)
        {
            return Result.Failure<EvalRunDto>(clientResult.Error);
        }

        var runResult = EvalRun.Create(command.DatasetId, command.ModelName, command.PromptVersion, command.SystemPrompt);
        if (runResult.IsFailure)
        {
            return Result.Failure<EvalRunDto>(runResult.Error);
        }

        var run = runResult.Value;
        run.MarkRunning();
        await evalRuns.AddAsync(run, cancellationToken);

        var llmClient = clientResult.Value;
        using var semaphore = new SemaphoreSlim(Math.Max(1, maxConcurrency));

        try
        {
            var tasks = dataset.TestCases.Select(async testCase =>
            {
                await semaphore.WaitAsync(cancellationToken);
                try
                {
                    var sw = Stopwatch.StartNew();
                    var response = await llmClient.CompleteAsync(
                        new LlmRequest(command.ModelName, command.SystemPrompt, testCase.Input),
                        cancellationToken);
                    sw.Stop();

                    var verdicts = new List<EvalVerdict>();
                    foreach (var evaluator in _evaluators.Where(e => e.CanEvaluate(testCase)))
                    {
                        var verdict = await evaluator.EvaluateAsync(testCase, response.Text, cancellationToken);
                        verdicts.Add(verdict);
                    }

                    var passed = verdicts.Count == 0 || verdicts.All(v => v.Passed);
                    return new EvalCaseResult(
                        run.Id,
                        testCase.Id,
                        response.Text,
                        passed,
                        sw.ElapsedMilliseconds,
                        response.InputTokens,
                        response.OutputTokens,
                        response.CostUsd,
                        JsonSerializer.Serialize(verdicts));
                }
                finally
                {
                    semaphore.Release();
                }
            });

            var results = await Task.WhenAll(tasks);
            run.Complete(results);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            return Result.Success(ToDto(run));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            run.MarkFailed(ex.Message);
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
            return Result.Failure<EvalRunDto>(Error.Failure("EvalRun.ExecutionFailed", ex.Message));
        }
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
                r.CompletedAt))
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
                r.VerdictsJson)).ToList());
}
