namespace EvalDiff.Application.Evaluations;

public sealed record EvalRunJob(
    Guid RunId,
    TriggerEvalRunCommand Command,
    int MaxConcurrency);

public sealed record WorkerQueueSnapshot(
    string ExecutionMode,
    bool IsDurableQueue,
    int QueueDepth,
    int QueueCapacity,
    int ActiveJobs,
    int MaxConcurrentRuns,
    long TotalEnqueuedJobs,
    long TotalCompletedJobs,
    long TotalFailedJobs,
    long TotalCancelledJobs);

/// <summary>
/// Pluggable job queue abstraction for asynchronous evaluation execution.
/// Backed by bounded System.Threading.Channels by default; swappable for Redis Streams / RabbitMQ in distributed deployments.
/// </summary>
public interface IEvalJobQueue
{
    bool IsDurable { get; }
    ValueTask<bool> TryEnqueueAsync(EvalRunJob job, CancellationToken cancellationToken = default);
    IAsyncEnumerable<EvalRunJob> DequeueAllAsync(CancellationToken cancellationToken);
    void RecordJobStarted();
    void RecordJobCompleted();
    void RecordJobFailed();
    void RecordJobCancelled();
    WorkerQueueSnapshot GetSnapshot();
}

/// <summary>
/// Coordinates graceful cancellation of in-flight background worker jobs across HTTP and worker scopes.
/// </summary>
public interface IEvalRunCancellationRegistry
{
    CancellationToken Register(Guid runId, CancellationToken hostStoppingToken);
    bool TryCancel(Guid runId);
    bool IsCancellationRequested(Guid runId);
    void Unregister(Guid runId);
}
