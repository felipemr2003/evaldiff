using System.Threading.Channels;
using EvalDiff.Application.Evaluations;
using Microsoft.Extensions.Options;

namespace EvalDiff.Infrastructure.Dispatch;

/// <summary>
/// Bounded in-process job queue backed by System.Threading.Channels.
/// Exact seam where Redis Streams or RabbitMQ plugs in via IEvalJobQueue without touching Domain or Application.
/// </summary>
public sealed class ChannelEvalJobQueue : IEvalJobQueue
{
    private static readonly TimeSpan EnqueueBackpressureTimeout = TimeSpan.FromSeconds(2);

    private readonly Channel<EvalRunJob> _channel;
    private readonly string _executionMode;
    private readonly int _capacity;
    private readonly int _maxConcurrentRuns;

    private int _activeJobs;
    private long _totalEnqueued;
    private long _totalCompleted;
    private long _totalFailed;
    private long _totalCancelled;

    public ChannelEvalJobQueue(IOptions<EvalEngineOptions> options)
    {
        var cfg = options.Value;
        _executionMode = cfg.ExecutionMode.ToString();
        _capacity = Math.Clamp(cfg.JobQueueCapacity, 1, 1000);
        _maxConcurrentRuns = Math.Clamp(cfg.MaxConcurrentRuns, 1, 10);

        _channel = Channel.CreateBounded<EvalRunJob>(new BoundedChannelOptions(_capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false
        });
    }

    public bool IsDurable => false;

    public async ValueTask<bool> TryEnqueueAsync(EvalRunJob job, CancellationToken cancellationToken = default)
    {
        if (_channel.Writer.TryWrite(job))
        {
            Interlocked.Increment(ref _totalEnqueued);
            return true;
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(EnqueueBackpressureTimeout);

        try
        {
            await _channel.Writer.WriteAsync(job, timeoutCts.Token);
            Interlocked.Increment(ref _totalEnqueued);
            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (ChannelClosedException)
        {
            return false;
        }
    }

    public async IAsyncEnumerable<EvalRunJob> DequeueAllAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var job in _channel.Reader.ReadAllAsync(cancellationToken))
        {
            yield return job;
        }
    }

    public void RecordJobStarted() => Interlocked.Increment(ref _activeJobs);

    public void RecordJobCompleted()
    {
        DecrementClamped(ref _activeJobs);
        Interlocked.Increment(ref _totalCompleted);
    }

    public void RecordJobFailed()
    {
        DecrementClamped(ref _activeJobs);
        Interlocked.Increment(ref _totalFailed);
    }

    public void RecordJobCancelled()
    {
        DecrementClamped(ref _activeJobs);
        Interlocked.Increment(ref _totalCancelled);
    }

    public WorkerQueueSnapshot GetSnapshot() => new(
        ExecutionMode: _executionMode,
        IsDurableQueue: IsDurable,
        QueueDepth: _channel.Reader.CanCount ? _channel.Reader.Count : 0,
        QueueCapacity: _capacity,
        ActiveJobs: Volatile.Read(ref _activeJobs),
        MaxConcurrentRuns: _maxConcurrentRuns,
        TotalEnqueuedJobs: Interlocked.Read(ref _totalEnqueued),
        TotalCompletedJobs: Interlocked.Read(ref _totalCompleted),
        TotalFailedJobs: Interlocked.Read(ref _totalFailed),
        TotalCancelledJobs: Interlocked.Read(ref _totalCancelled));

    private static void DecrementClamped(ref int field)
    {
        while (true)
        {
            var current = Volatile.Read(ref field);
            if (current <= 0) return;
            if (Interlocked.CompareExchange(ref field, current - 1, current) == current) return;
        }
    }
}
