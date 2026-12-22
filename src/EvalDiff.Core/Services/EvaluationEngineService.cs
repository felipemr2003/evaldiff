using System.Diagnostics;
using System.Text.Json;
using EvalDiff.Core.Common;
using EvalDiff.Core.Entities;
using EvalDiff.Core.Interfaces;
using EvalDiff.Core.Models;

namespace EvalDiff.Core.Services;

public sealed class EvaluationEngineService(
    IDatasetRepository datasets,
    IEvalRunRepository evalRuns,
    IUnitOfWork unitOfWork,
    ILlmClientFactory llmClientFactory,
    IEnumerable<IEvaluator> evaluators)
{
    private readonly IReadOnlyList<IEvaluator> _evaluators = evaluators.ToList();

    public async Task<Result<EvalRun>> ExecuteRunAsync(
        Guid datasetId,
        string modelName,
        string promptVersion,
        string systemPrompt,
        int maxConcurrency = 5,
        CancellationToken cancellationToken = default)
    {
        var dataset = await datasets.GetByIdWithCasesAsync(datasetId, cancellationToken);
        if (dataset is null)
        {
            return Result.Failure<EvalRun>(Error.NotFound("Dataset.NotFound", $"Dataset '{datasetId}' was not found."));
        }

        if (dataset.TestCases.Count == 0)
        {
            return Result.Failure<EvalRun>(Error.Validation("Dataset.Empty", "Dataset must contain at least one test case."));
        }

        var clientResult = llmClientFactory.Resolve(modelName);
        if (clientResult.IsFailure)
        {
            return Result.Failure<EvalRun>(clientResult.Error);
        }

        var runResult = EvalRun.Create(datasetId, modelName, promptVersion, systemPrompt);
        if (runResult.IsFailure)
        {
            return runResult;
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
                        new LlmRequest(modelName, systemPrompt, testCase.Input),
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

            return Result.Success(run);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            run.MarkFailed(ex.Message);
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
            return Result.Failure<EvalRun>(Error.Failure("EvalRun.ExecutionFailed", ex.Message));
        }
    }
}
