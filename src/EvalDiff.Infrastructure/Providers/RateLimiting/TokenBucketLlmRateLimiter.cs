using System.Collections.Concurrent;
using EvalDiff.Application.Providers;
using Microsoft.Extensions.Options;

namespace EvalDiff.Infrastructure.Providers.RateLimiting;

/// <summary>
/// Thread-safe per-provider Dual Token-Bucket Rate Limiter (RPM + TPM).
/// Uses FIFO SemaphoreSlim wait gate + nanosecond Lock state mutations + monotonic TimeProvider
/// with oversized-prompt deadlock guard and post-response token reconciliation.
/// </summary>
public sealed class TokenBucketLlmRateLimiter : ILlmRateLimiter, IDisposable
{
    private readonly bool _globalEnabled;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, ProviderBucket> _buckets = new(StringComparer.OrdinalIgnoreCase);

    public TokenBucketLlmRateLimiter(
        IOptions<LlmRateLimitOptions> options,
        TimeProvider? timeProvider = null)
    {
        var cfg = options.Value;
        _globalEnabled = cfg.Enabled;
        _timeProvider = timeProvider ?? TimeProvider.System;

        foreach (var (provider, policy) in cfg.Providers)
        {
            _buckets[provider] = new ProviderBucket(provider, policy, _timeProvider);
        }
    }

    public async ValueTask<RateLimitLease> AcquireAsync(
        string providerName,
        int estimatedTokens,
        CancellationToken cancellationToken = default)
    {
        var safeEstimate = Math.Max(1, estimatedTokens);
        if (!_globalEnabled || string.IsNullOrWhiteSpace(providerName))
        {
            return new RateLimitLease(TimeSpan.Zero, safeEstimate);
        }

        if (!_buckets.TryGetValue(providerName.Trim(), out var bucket))
        {
            return new RateLimitLease(TimeSpan.Zero, safeEstimate);
        }

        return await bucket.AcquireAsync(safeEstimate, cancellationToken);
    }

    public void ReconcileTokens(string providerName, int estimatedTokens, int actualTokens)
    {
        if (!_globalEnabled || string.IsNullOrWhiteSpace(providerName))
        {
            return;
        }

        if (_buckets.TryGetValue(providerName.Trim(), out var bucket))
        {
            bucket.Reconcile(Math.Max(0, estimatedTokens), Math.Max(0, actualTokens));
        }
    }

    public IReadOnlyList<ProviderRateLimitSnapshot> GetSnapshots() =>
        _buckets.Values
            .OrderBy(b => b.Provider, StringComparer.OrdinalIgnoreCase)
            .Select(b => b.GetSnapshot(_globalEnabled))
            .ToList();

    public void Dispose()
    {
        foreach (var bucket in _buckets.Values)
        {
            bucket.Dispose();
        }
    }

    private sealed class ProviderBucket : IDisposable
    {
        private readonly Lock _stateLock = new();
        private readonly SemaphoreSlim _acquireGate = new(1, 1);
        private readonly TimeProvider _timeProvider;
        private readonly bool _enabled;
        private readonly int _rpmCapacity;
        private readonly int _tpmCapacity;
        private readonly double _rpmPerSecond;
        private readonly double _tpmPerSecond;

        private double _rpmTokens;
        private double _tpmTokens;
        private long _lastRefillTimestamp;
        private long _totalRequests;
        private long _throttledRequests;
        private double _totalWaitMs;

        public ProviderBucket(string provider, ProviderRateLimitPolicy policy, TimeProvider timeProvider)
        {
            Provider = provider;
            _timeProvider = timeProvider;
            _enabled = policy.Enabled;
            _rpmCapacity = Math.Max(1, policy.RequestsPerMinute);
            _tpmCapacity = Math.Max(1, policy.TokensPerMinute);
            _rpmPerSecond = _rpmCapacity / 60.0;
            _tpmPerSecond = _tpmCapacity / 60.0;
            _rpmTokens = _rpmCapacity;
            _tpmTokens = _tpmCapacity;
            _lastRefillTimestamp = _timeProvider.GetTimestamp();
        }

        public string Provider { get; }

        public async ValueTask<RateLimitLease> AcquireAsync(int estimatedTokens, CancellationToken cancellationToken)
        {
            if (!_enabled)
            {
                lock (_stateLock)
                {
                    _totalRequests++;
                }
                return new RateLimitLease(TimeSpan.Zero, estimatedTokens);
            }

            var waitStart = _timeProvider.GetTimestamp();
            var wasThrottled = false;

            // Oversized prompt deadlock guard: never require more than full bucket capacity to proceed.
            var requiredTpm = Math.Min(estimatedTokens, _tpmCapacity);

            await _acquireGate.WaitAsync(cancellationToken);
            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    TimeSpan delay;
                    lock (_stateLock)
                    {
                        RefillLocked();

                        if (_rpmTokens >= 1.0 && _tpmTokens >= requiredTpm)
                        {
                            _rpmTokens -= 1.0;
                            // Deduct full estimate (clamped at -capacity) and return ACTUAL deducted tokens
                            // so ReconcileTokens can never over-refund an oversized prompt and bypass TPM quotas.
                            var previousTpm = _tpmTokens;
                            _tpmTokens = Math.Max(-_tpmCapacity, _tpmTokens - estimatedTokens);
                            var actualReserved = (int)Math.Round(previousTpm - _tpmTokens, MidpointRounding.AwayFromZero);
                            _totalRequests++;

                            var totalWait = _timeProvider.GetElapsedTime(waitStart);
                            var effectiveWait = wasThrottled || totalWait.TotalMilliseconds >= 5.0
                                ? totalWait
                                : TimeSpan.Zero;
                            if (effectiveWait > TimeSpan.Zero)
                            {
                                _throttledRequests++;
                                _totalWaitMs += effectiveWait.TotalMilliseconds;
                            }

                            return new RateLimitLease(effectiveWait, Math.Max(0, actualReserved));
                        }

                        var rpmDeficit = Math.Max(0.0, 1.0 - _rpmTokens);
                        var tpmDeficit = Math.Max(0.0, requiredTpm - _tpmTokens);
                        var waitSeconds = Math.Max(rpmDeficit / _rpmPerSecond, tpmDeficit / _tpmPerSecond);
                        var clampedMs = Math.Clamp(Math.Ceiling(waitSeconds * 1000.0), 10.0, 60_000.0);
                        delay = TimeSpan.FromMilliseconds(clampedMs);
                        wasThrottled = true;
                    }

                    await Task.Delay(delay, _timeProvider, cancellationToken);
                }
            }
            finally
            {
                try
                {
                    _acquireGate.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Safe during host shutdown
                }
            }
        }

        public void Reconcile(int estimatedTokens, int actualTokens)
        {
            if (!_enabled)
            {
                return;
            }

            lock (_stateLock)
            {
                RefillLocked();
                var delta = (double)actualTokens - estimatedTokens;
                _tpmTokens = Math.Clamp(_tpmTokens - delta, -_tpmCapacity, _tpmCapacity);
            }
        }

        public ProviderRateLimitSnapshot GetSnapshot(bool globalEnabled)
        {
            lock (_stateLock)
            {
                RefillLocked();
                return new ProviderRateLimitSnapshot(
                    Provider: Provider,
                    Enabled: globalEnabled && _enabled,
                    RequestsPerMinute: _rpmCapacity,
                    AvailableRpmTokens: Math.Round(Math.Max(0.0, _rpmTokens), 2),
                    TokensPerMinute: _tpmCapacity,
                    AvailableTpmTokens: Math.Round(Math.Max(0.0, _tpmTokens), 0),
                    TotalRequests: _totalRequests,
                    ThrottledRequests: _throttledRequests,
                    TotalWaitMs: Math.Round(_totalWaitMs, 1));
            }
        }

        private void RefillLocked()
        {
            var now = _timeProvider.GetTimestamp();
            var elapsedSec = _timeProvider.GetElapsedTime(_lastRefillTimestamp, now).TotalSeconds;
            if (elapsedSec > 0)
            {
                _rpmTokens = Math.Min(_rpmCapacity, _rpmTokens + (elapsedSec * _rpmPerSecond));
                _tpmTokens = Math.Min(_tpmCapacity, _tpmTokens + (elapsedSec * _tpmPerSecond));
                _lastRefillTimestamp = now;
            }
        }

        public void Dispose() => _acquireGate.Dispose();
    }
}
