using System.Collections.Concurrent;
using EvalDiff.Application.Evaluations;

namespace EvalDiff.Infrastructure.Dispatch;

/// <summary>
/// Thread-safe registry tracking active CancellationTokenSources per in-flight EvalRunId,
/// synchronizing Cancel() and Dispose() per entry via Lock so concurrent HTTP cancellation
/// and worker cleanup can never race or leak CancellationTokenRegistrations.
/// </summary>
public sealed class EvalRunCancellationRegistry : IEvalRunCancellationRegistry, IDisposable
{
    private sealed class Entry : IDisposable
    {
        private readonly Lock _sync = new();
        private readonly CancellationTokenSource _userCts;
        private readonly CancellationTokenSource _linkedCts;
        private bool _disposed;

        public Entry(CancellationToken hostStoppingToken)
        {
            _userCts = new CancellationTokenSource();
            _linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_userCts.Token, hostStoppingToken);
        }

        public CancellationToken Token => _linkedCts.Token;

        public bool IsUserCancelled
        {
            get
            {
                lock (_sync)
                {
                    return !_disposed && _userCts.IsCancellationRequested;
                }
            }
        }

        public bool TryCancel()
        {
            lock (_sync)
            {
                if (_disposed) return false;
                _userCts.Cancel();
                return true;
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
                _linkedCts.Dispose();
                _userCts.Dispose();
            }
        }
    }

    private readonly ConcurrentDictionary<Guid, Entry> _entries = new();
    private volatile bool _disposed;

    public CancellationToken Register(Guid runId, CancellationToken hostStoppingToken)
    {
        if (_disposed)
        {
            return new CancellationToken(canceled: true);
        }

        var next = new Entry(hostStoppingToken);
        Entry? replaced = null;

        _entries.AddOrUpdate(
            runId,
            _ => next,
            (_, existing) =>
            {
                replaced = existing;
                return next;
            });

        replaced?.Dispose();
        return next.Token;
    }

    public bool TryCancel(Guid runId) =>
        _entries.TryGetValue(runId, out var entry) && entry.TryCancel();

    public bool IsCancellationRequested(Guid runId) =>
        _entries.TryGetValue(runId, out var entry) && entry.IsUserCancelled;

    public void Unregister(Guid runId)
    {
        if (_entries.TryRemove(runId, out var entry))
        {
            entry.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var key in _entries.Keys.ToArray())
        {
            Unregister(key);
        }
    }
}
