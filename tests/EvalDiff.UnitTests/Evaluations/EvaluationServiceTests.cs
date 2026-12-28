using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Application.Datasets;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Evaluations.Evaluators;
using EvalDiff.Domain.Common;
using EvalDiff.Domain.Datasets;
using EvalDiff.Domain.Evaluations;
using EvalDiff.Infrastructure.Providers;

namespace EvalDiff.UnitTests.Evaluations;

public sealed class EvaluationServiceTests
{
    [Fact]
    public async Task ExecuteRunAsync_ComputesPassRateAndPersistsRun_UsingFakeLlmClient()
    {
        var dataset = Dataset.Create("Support Bot Suite", "Regression suite").Value;
        dataset.AddTestCase("How to cancel?", expectedOutput: "cancel", requireValidJson: true);
        dataset.AddTestCase("Where is my invoice?", expectedOutput: "invoice", requireValidJson: true);

        var datasetRepo = new InMemoryDatasetRepository(dataset);
        var runRepo = new InMemoryEvalRunRepository();
        var unitOfWork = new FakeUnitOfWork();
        var factory = new LlmClientFactory([new FakeLlmClient()]);
        IEvaluator[] evaluators = [new ValidJsonEvaluator(), new ContainsExpectedEvaluator()];

        var service = new EvaluationService(datasetRepo, runRepo, unitOfWork, factory, evaluators);

        var result = await service.ExecuteRunAsync(new TriggerEvalRunCommand(
            dataset.Id,
            ModelName: "fake-v1",
            PromptVersion: "v1.0.0",
            SystemPrompt: "Be helpful."));

        Assert.True(result.IsSuccess);
        Assert.Equal(nameof(EvalRunStatus.Completed), result.Value.Status);
        Assert.Equal(1.0, result.Value.PassRate);
        Assert.Equal(2, result.Value.Results.Count);
        Assert.Equal(1, unitOfWork.SaveCalls);
    }

    [Fact]
    public async Task ExecuteRunAsync_ReturnsNotFound_WhenDatasetDoesNotExist()
    {
        var service = new EvaluationService(
            new InMemoryDatasetRepository(),
            new InMemoryEvalRunRepository(),
            new FakeUnitOfWork(),
            new LlmClientFactory([new FakeLlmClient()]),
            []);

        var result = await service.ExecuteRunAsync(new TriggerEvalRunCommand(Guid.NewGuid(), "fake-v1", "v1", "prompt"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.NotFound, result.Error.Type);
    }

    [Fact]
    public async Task ExecuteRunAsync_RunsLlmJudge_AndAggregatesJudgeCostAndTokens()
    {
        var dataset = Dataset.Create("Faithfulness Suite", "RAG groundedness checks").Value;
        dataset.AddTestCase("What is the SLA?", expectedContext: "Support responds within 24 hours.");

        var judgeClient = new FixedJudgeClient(
            """{"verdict":"PASS","reason":"Response aligns with 24h SLA."}""",
            inputTokens: 100,
            outputTokens: 20,
            costUsd: 0.00025m);
        var factory = new LlmClientFactory([new FakeLlmClient(), judgeClient]);
        var judgeEvaluator = new LlmJudgeEvaluator(
            factory,
            Microsoft.Extensions.Options.Options.Create(new LlmJudgeOptions
            {
                Enabled = true,
                JudgeModel = "judge-test"
            }));

        var service = new EvaluationService(
            new InMemoryDatasetRepository(dataset),
            new InMemoryEvalRunRepository(),
            new FakeUnitOfWork(),
            factory,
            [judgeEvaluator]);

        var result = await service.ExecuteRunAsync(new TriggerEvalRunCommand(
            dataset.Id,
            ModelName: "fake-v1",
            PromptVersion: "v2.0.0",
            SystemPrompt: "Answer accurately."));

        Assert.True(result.IsSuccess);
        Assert.Equal(1.0, result.Value.PassRate);
        Assert.Equal(0.00025m, result.Value.TotalCostUsd);
        var caseResult = Assert.Single(result.Value.Results);
        Assert.Contains("LlmJudge", caseResult.VerdictsJson);
        Assert.True(caseResult.InputTokens >= 100);
        Assert.True(caseResult.OutputTokens >= 20);
    }

    [Fact]
    public async Task ExecuteRunAsync_ReturnsValidationError_WhenExplicitJudgeModelIsUnsupported()
    {
        var dataset = Dataset.Create("Support Suite", "Test").Value;
        dataset.AddTestCase("Hello?", expectedContext: "Say hello.");

        var service = new EvaluationService(
            new InMemoryDatasetRepository(dataset),
            new InMemoryEvalRunRepository(),
            new FakeUnitOfWork(),
            new LlmClientFactory([new FakeLlmClient()]),
            []);

        var result = await service.ExecuteRunAsync(new TriggerEvalRunCommand(
            dataset.Id,
            ModelName: "fake-v1",
            PromptVersion: "v1",
            SystemPrompt: "Be helpful.",
            JudgeModel: "unsupported-model-xyz"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }

    private sealed class FixedJudgeClient(string text, int inputTokens, int outputTokens, decimal costUsd)
        : EvalDiff.Application.Providers.ILlmClient
    {
        public string ProviderName => "FixedJudge";

        public bool SupportsModel(string modelName) =>
            modelName.StartsWith("judge-", StringComparison.OrdinalIgnoreCase);

        public Task<EvalDiff.Application.Providers.LlmResponse> CompleteAsync(
            EvalDiff.Application.Providers.LlmRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new EvalDiff.Application.Providers.LlmResponse(text, inputTokens, outputTokens, costUsd));
    }

    private sealed class InMemoryDatasetRepository(params Dataset[] seed) : IDatasetRepository
    {
        private readonly List<Dataset> _items = [.. seed];
        public Task<Dataset?> GetByIdWithCasesAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(_items.FirstOrDefault(d => d.Id == id));
        public Task<TestCase?> GetTestCaseByIdAsync(Guid testCaseId, CancellationToken ct = default) =>
            Task.FromResult(_items.SelectMany(d => d.TestCases).FirstOrDefault(tc => tc.Id == testCaseId));
        public Task<IReadOnlyList<Dataset>> ListAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Dataset>>(_items);
        public Task AddAsync(Dataset dataset, CancellationToken ct = default)
        {
            _items.Add(dataset);
            return Task.CompletedTask;
        }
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
        public Task<bool> TryTransitionStatusAsync(Guid id, EvalRunStatus expectedStatus, EvalRunStatus newStatus, string? failureReason = null, DateTimeOffset? completedAt = null, CancellationToken ct = default) =>
            Task.FromResult(true);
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
