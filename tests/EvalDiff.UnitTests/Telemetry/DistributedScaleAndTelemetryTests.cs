using System.Text.Json;
using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Application.Datasets;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Evaluations.Evaluators;
using EvalDiff.Application.Providers;
using EvalDiff.Domain.Common;
using EvalDiff.Domain.Datasets;
using EvalDiff.Domain.Evaluations;
using EvalDiff.Infrastructure.Dispatch;
using EvalDiff.Infrastructure.Providers;
using EvalDiff.Infrastructure.Providers.RateLimiting;
using EvalDiff.Infrastructure.Telemetry;
using Microsoft.Extensions.Options;

namespace EvalDiff.UnitTests.Telemetry;

public sealed class DistributedScaleAndTelemetryTests
{
    [Fact]
    public async Task TokenBucketRateLimiter_ThrottlesWhenRpmExhausted_ReconcilesTpm_AndHandlesOversizedPrompts()
    {
        var opts = Options.Create(new LlmRateLimitOptions
        {
            Enabled = true,
            Providers = new Dictionary<string, ProviderRateLimitPolicy>(StringComparer.OrdinalIgnoreCase)
            {
                ["TestProvider"] = new()
                {
                    Enabled = true,
                    RequestsPerMinute = 60, // 1 req/sec -> capacity 60
                    TokensPerMinute = 1000
                }
            }
        });

        using var limiter = new TokenBucketLlmRateLimiter(opts);

        // Oversized prompt (> 1000 TPM capacity) must NOT deadlock; succeeds immediately on full bucket
        // and returns ACTUAL deducted tokens (2000: from +1000 down to -1000 floor), preventing TPM bypass.
        var oversizedLease = await limiter.AcquireAsync("TestProvider", estimatedTokens: 5000);
        Assert.Equal(TimeSpan.Zero, oversizedLease.WaitDuration);
        Assert.Equal(2000, oversizedLease.ReservedTokens);

        // If actual tokens were 1500 (still > 1000 capacity!), reconciling against actualReserved (2000)
        // refunds only 500 -> bucket stays in debt (-500, reported as 0 available), NOT refilled to 1000!
        limiter.ReconcileTokens("TestProvider", oversizedLease.ReservedTokens, actualTokens: 1500);

        var snap = Assert.Single(limiter.GetSnapshots());
        Assert.Equal("TestProvider", snap.Provider);
        Assert.True(snap.Enabled);
        Assert.Equal(1, snap.TotalRequests);
        Assert.Equal(0, snap.ThrottledRequests);
        Assert.InRange(snap.AvailableTpmTokens, 0, 50);
    }

    [Fact]
    public async Task TokenBucketRateLimiter_RespectsCancellationWhileWaiting_WithoutLeakingPermits()
    {
        var opts = Options.Create(new LlmRateLimitOptions
        {
            Enabled = true,
            Providers = new Dictionary<string, ProviderRateLimitPolicy>(StringComparer.OrdinalIgnoreCase)
            {
                ["SlowProvider"] = new()
                {
                    Enabled = true,
                    RequestsPerMinute = 1, // 1 req per 60s
                    TokensPerMinute = 10_000
                }
            }
        });

        using var limiter = new TokenBucketLlmRateLimiter(opts);

        // Exhaust the single RPM permit
        var first = await limiter.AcquireAsync("SlowProvider", estimatedTokens: 100);
        Assert.Equal(TimeSpan.Zero, first.WaitDuration);

        // Second request must block and honor immediate cancellation
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => limiter.AcquireAsync("SlowProvider", estimatedTokens: 100, cts.Token).AsTask());

        var snap = Assert.Single(limiter.GetSnapshots());
        Assert.Equal(1, snap.TotalRequests); // Cancelled caller did not leak a permit or bump count
    }

    [Fact]
    public async Task GenAiTelemetryCollector_CapturesSemanticSpans_WrapsRingBufferAt50_AndNeverExposesPromptsOrCanaries()
    {
        using var collector = new GenAiTelemetryCollector();
        using var telemetry = new GenAiTelemetry(collector);
        using var limiter = new TokenBucketLlmRateLimiter(Options.Create(new LlmRateLimitOptions()));

        var factory = new LlmClientFactory([new FakeLlmClient()], limiter, telemetry);
        var client = factory.Resolve("fake-gpt-4o-mini").Value;

        const string secretCanary = "EVALDIFF-CANARY-SUPERSECRET999";
        const string sensitiveUserPrompt = "My SSN is 123-45-6789 and email is alice@corp.example";

        // Emit 55 spans to prove bounded 50-span ring wraparound
        for (var i = 0; i < 55; i++)
        {
            await client.CompleteAsync(new LlmRequest(
                "fake-gpt-4o-mini",
                $"Internal system prompt [{secretCanary}]",
                $"{sensitiveUserPrompt} #{i}",
                Temperature: 0.2));
        }

        var snapshot = collector.GetSnapshot();
        Assert.Equal(GenAiTelemetry.SourceName, snapshot.SourceName);
        Assert.Equal(55, snapshot.Totals.TotalRequests);
        Assert.Equal(GenAiTelemetryCollector.RingCapacity, snapshot.RecentSpans.Count); // strictly capped at 50
        Assert.All(snapshot.RecentSpans, s =>
        {
            Assert.Equal("chat", s.OperationName);
            Assert.Equal("evaldiff.fake", s.GenAiSystem);
            Assert.Equal("fake-gpt-4o-mini", s.Model);
            Assert.Equal("Ok", s.Status);
            Assert.True(s.InputTokens > 0);
        });

        // Strict zero-PII / zero-canary check on serialized telemetry snapshot
        var json = JsonSerializer.Serialize(snapshot);
        Assert.DoesNotContain(secretCanary, json);
        Assert.DoesNotContain("123-45-6789", json);
        Assert.DoesNotContain("alice@corp.example", json);
    }

    [Fact]
    public async Task AsyncEnqueueExecuteAndCancelLifecycle_TransitionsCleanlyThroughPendingRunningCompletedAndCancelled()
    {
        var dataset = Dataset.Create("Async Suite", "Worker test").Value;
        dataset.AddTestCase("How do I cancel?", expectedOutput: "Simulated", requireValidJson: true);

        var runRepo = new InMemoryEvalRunRepository();
        var uow = new FakeUnitOfWork();
        var queue = new ChannelEvalJobQueue(Options.Create(new EvalEngineOptions { JobQueueCapacity = 10, MaxConcurrentRuns = 2 }));
        using var cancelRegistry = new EvalRunCancellationRegistry();
        var factory = new LlmClientFactory([new FakeLlmClient()]);

        var service = new EvaluationService(
            new InMemoryDatasetRepository(dataset),
            runRepo,
            uow,
            factory,
            [new ValidJsonEvaluator(), new ContainsExpectedEvaluator()],
            Options.Create(new EvalEngineOptions()),
            queue,
            cancelRegistry);

        // 1. Enqueue returns Pending & persists BEFORE enqueueing
        var enqueueResult = await service.EnqueueRunAsync(new TriggerEvalRunCommand(
            dataset.Id, "fake-gpt-4o-mini", "v3.2-async", "Return JSON."));

        Assert.True(enqueueResult.IsSuccess);
        Assert.Equal(nameof(EvalRunStatus.Pending), enqueueResult.Value.Status);
        Assert.Equal(1, uow.SaveCalls);
        Assert.Equal(1, queue.GetSnapshot().QueueDepth);

        // 2. Worker executes persisted run -> transitions Pending -> Running -> Completed
        var execResult = await service.ExecutePersistedRunAsync(
            enqueueResult.Value.Id,
            new TriggerEvalRunCommand(dataset.Id, "fake-gpt-4o-mini", "v3.2-async", "Return JSON."),
            maxConcurrency: 2);

        Assert.True(execResult.IsSuccess);
        Assert.Equal(nameof(EvalRunStatus.Completed), execResult.Value.Status);
        Assert.Equal(1.0, execResult.Value.PassRate);
        Assert.Single(execResult.Value.Results);

        // 3. Attempting to cancel an already Completed run returns Conflict
        var cancelCompleted = await service.CancelRunAsync(enqueueResult.Value.Id);
        Assert.True(cancelCompleted.IsFailure);
        Assert.Equal(ErrorType.Conflict, cancelCompleted.Error.Type);

        // 4. Enqueue a second run and cancel while still Pending -> transitions to Cancelled cleanly
        var secondEnqueue = await service.EnqueueRunAsync(new TriggerEvalRunCommand(
            dataset.Id, "fake-gpt-4o-mini", "v3.2-cancel", "Return JSON."));
        Assert.True(secondEnqueue.IsSuccess);

        var cancelPending = await service.CancelRunAsync(secondEnqueue.Value.Id);
        Assert.True(cancelPending.IsSuccess);
        Assert.Equal(nameof(EvalRunStatus.Cancelled), cancelPending.Value.Status);

        // Worker dequeuing an already-cancelled Pending run must skip LLM calls cleanly
        var skippedExec = await service.ExecutePersistedRunAsync(
            secondEnqueue.Value.Id,
            new TriggerEvalRunCommand(dataset.Id, "fake-gpt-4o-mini", "v3.2-cancel", "Return JSON."),
            maxConcurrency: 2);
        Assert.True(skippedExec.IsSuccess);
        Assert.Equal(nameof(EvalRunStatus.Cancelled), skippedExec.Value.Status);
        Assert.Empty(skippedExec.Value.Results);
    }

    private sealed class InMemoryDatasetRepository(Dataset dataset) : IDatasetRepository
    {
        public Task AddAsync(Dataset d, CancellationToken ct = default) => Task.CompletedTask;
        public Task<Dataset?> GetByIdWithCasesAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult<Dataset?>(id == dataset.Id ? dataset : null);
        public Task<TestCase?> GetTestCaseByIdAsync(Guid testCaseId, CancellationToken ct = default) =>
            Task.FromResult(dataset.TestCases.FirstOrDefault(tc => tc.Id == testCaseId));
        public Task<IReadOnlyList<Dataset>> ListAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Dataset>>([dataset]);
    }

    private sealed class InMemoryEvalRunRepository : IEvalRunRepository
    {
        public List<EvalRun> Items { get; } = [];
        public Task<EvalRun?> GetByIdWithResultsAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(Items.FirstOrDefault(r => r.Id == id));
        public Task<EvalRun?> GetForUpdateAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(Items.FirstOrDefault(r => r.Id == id));
        public Task<EvalCaseResult?> GetCaseResultByIdAsync(Guid caseResultId, CancellationToken ct = default) =>
            Task.FromResult(Items.SelectMany(r => r.Results).FirstOrDefault(c => c.Id == caseResultId));
        public Task<IReadOnlyList<EvalRun>> ListByDatasetAsync(Guid datasetId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<EvalRun>>(Items.Where(r => r.DatasetId == datasetId).ToList());
        public Task AddAsync(EvalRun evalRun, CancellationToken ct = default)
        {
            Items.Add(evalRun);
            return Task.CompletedTask;
        }
        public Task AddCaseResultsAsync(IEnumerable<EvalCaseResult> results, CancellationToken ct = default) =>
            Task.CompletedTask;
        public Task<bool> TryTransitionStatusAsync(
            Guid id,
            EvalRunStatus expectedStatus,
            EvalRunStatus newStatus,
            string? failureReason = null,
            DateTimeOffset? completedAt = null,
            CancellationToken ct = default)
        {
            var run = Items.FirstOrDefault(r => r.Id == id);
            if (run is null || run.Status != expectedStatus)
            {
                return Task.FromResult(false);
            }

            if (newStatus == EvalRunStatus.Running) return Task.FromResult(run.TryMarkRunning());
            if (newStatus == EvalRunStatus.Cancelled) return Task.FromResult(run.TryMarkCancelled(failureReason));
            if (newStatus == EvalRunStatus.Failed) { run.MarkFailed(failureReason ?? "Failed"); return Task.FromResult(true); }
            return Task.FromResult(false);
        }
        public Task<int> MarkOrphanedRunsAsFailedAsync(bool includePending, DateTimeOffset createdBeforeUtc, string reason, CancellationToken ct = default) =>
            Task.FromResult(0);
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int SaveCalls { get; private set; }
        public Task<int> SaveChangesAsync(CancellationToken ct = default)
        {
            SaveCalls++;
            return Task.FromResult(1);
        }
    }
}
