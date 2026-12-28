using EvalDiff.Application.Evaluations;
using EvalDiff.Domain.Evaluations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EvalDiff.Infrastructure.Dispatch;

/// <summary>
/// Hosted background worker consuming queued EvalRunJob items across configurable concurrent worker loops,
/// recovering orphaned runs on startup, and supporting graceful per-run cancellation.
/// </summary>
public sealed class EvalRunBackgroundWorker(
    IEvalJobQueue jobQueue,
    IEvalRunCancellationRegistry cancellationRegistry,
    IServiceScopeFactory scopeFactory,
    IOptions<EvalEngineOptions> options,
    ILogger<EvalRunBackgroundWorker> logger) : BackgroundService
{
    private readonly DateTimeOffset _startupUtc = DateTimeOffset.UtcNow;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecoverOrphanedRunsAsync(stoppingToken);

        var workerCount = Math.Clamp(options.Value.MaxConcurrentRuns, 1, 10);
        logger.LogInformation(
            "EvalRunBackgroundWorker started with {WorkerCount} concurrent worker(s) (DurableQueue={IsDurable}).",
            workerCount,
            jobQueue.IsDurable);

        var workers = Enumerable.Range(1, workerCount)
            .Select(workerId => RunConsumerLoopAsync(workerId, stoppingToken))
            .ToArray();

        await Task.WhenAll(workers);
    }

    private async Task RecoverOrphanedRunsAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<IEvalRunRepository>();
            // Only recover runs created BEFORE worker startup so new incoming requests are never clobbered.
            var includePending = !jobQueue.IsDurable;
            var recovered = await repo.MarkOrphanedRunsAsFailedAsync(
                includePending,
                _startupUtc,
                "Worker restarted before evaluation completed.",
                stoppingToken);

            if (recovered > 0)
            {
                logger.LogWarning("Recovered {Count} orphaned EvalRun(s) on startup.", recovered);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Startup orphan EvalRun recovery skipped (database may not be migrated yet).");
        }
    }

    private async Task RunConsumerLoopAsync(int workerId, CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var job in jobQueue.DequeueAllAsync(stoppingToken))
            {
                jobQueue.RecordJobStarted();
                var runToken = cancellationRegistry.Register(job.RunId, stoppingToken);

                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var evaluationService = scope.ServiceProvider.GetRequiredService<IEvaluationService>();

                    var result = await evaluationService.ExecutePersistedRunAsync(
                        job.RunId,
                        job.Command,
                        job.MaxConcurrency,
                        runToken);

                    if (result.IsSuccess)
                    {
                        if (string.Equals(result.Value.Status, EvalRunStatus.Cancelled.ToString(), StringComparison.Ordinal))
                        {
                            jobQueue.RecordJobCancelled();
                        }
                        else if (string.Equals(result.Value.Status, EvalRunStatus.Completed.ToString(), StringComparison.Ordinal))
                        {
                            jobQueue.RecordJobCompleted();
                        }
                        else
                        {
                            jobQueue.RecordJobFailed();
                        }
                    }
                    else
                    {
                        jobQueue.RecordJobFailed();
                    }
                }
                catch (OperationCanceledException)
                {
                    var wasUserCancel = cancellationRegistry.IsCancellationRequested(job.RunId);
                    await EnsureTerminalStatusAsync(
                        job.RunId,
                        wasUserCancel ? EvalRunStatus.Cancelled : EvalRunStatus.Failed,
                        wasUserCancel ? "Cancelled by user request." : "Worker shut down before evaluation completed.");

                    if (wasUserCancel) jobQueue.RecordJobCancelled();
                    else jobQueue.RecordJobFailed();
                }
                catch (Exception ex)
                {
                    await EnsureTerminalStatusAsync(
                        job.RunId,
                        EvalRunStatus.Failed,
                        $"Evaluation worker encountered an unexpected {ex.GetType().Name}.");
                    jobQueue.RecordJobFailed();
                    logger.LogError(ex, "Worker #{WorkerId} encountered an unhandled error for EvalRun {RunId}.", workerId, job.RunId);
                }
                finally
                {
                    cancellationRegistry.Unregister(job.RunId);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown
        }
    }

    private async Task EnsureTerminalStatusAsync(Guid runId, EvalRunStatus targetStatus, string reason)
    {
        try
        {
            using var saveCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var scope = scopeFactory.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<IEvalRunRepository>();
            await repo.TryTransitionStatusAsync(runId, EvalRunStatus.Running, targetStatus, reason, DateTimeOffset.UtcNow, saveCts.Token);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not persist fallback terminal state for EvalRun {RunId}.", runId);
        }
    }
}
