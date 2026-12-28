using System.Net;
using System.Text;
using EvalDiff.Application.Embeddings;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Evaluations.Evaluators;
using EvalDiff.Application.Rag;
using EvalDiff.Domain.Datasets;
using EvalDiff.Domain.Evaluations;
using EvalDiff.Infrastructure.Embeddings;
using EvalDiff.Infrastructure.Providers.Gemini;
using Microsoft.Extensions.Options;

namespace EvalDiff.UnitTests.Rag;

public sealed class RagAndClusteringTests
{
    private readonly HashEmbeddingClient _embeddings = new();

    [Fact]
    public async Task HashEmbeddingClient_IsDeterministic_UnitNormalized_AndPreservesSemanticSimilarity()
    {
        var v1 = await _embeddings.EmbedAsync("Cancel reservation up to 24 hours before pickup via mobile app");
        var v2 = await _embeddings.EmbedAsync("Cancel reservation up to 24 hours before pickup via mobile app");
        var paraphrase = await _embeddings.EmbedAsync("Cancellations up to 24 hours before vehicle pickup in the app");
        var unrelated = await _embeddings.EmbedAsync("Electric vehicle charging stations and fast DC connector adapters");

        Assert.Equal(_embeddings.Dimensions, v1.Length);
        Assert.Equal(v1, v2);

        var norm = Math.Sqrt(v1.Sum(x => (double)x * x));
        Assert.InRange(norm, 0.999, 1.001);

        var simParaphrase = VectorMath.CosineSimilarity(v1, paraphrase);
        var simUnrelated = VectorMath.CosineSimilarity(v1, unrelated);
        Assert.True(simParaphrase > simUnrelated + 0.25,
            $"Expected paraphrase similarity ({simParaphrase:F3}) to significantly exceed unrelated ({simUnrelated:F3}).");
    }

    [Fact]
    public async Task SemanticSimilarityEvaluator_DisabledByDefault_AndUnwrapsJsonWhenEnabled()
    {
        var dataset = Dataset.Create("Support", "Desc").Value;
        var testCase = TestCase.Create(
            dataset.Id,
            "How do I cancel?",
            expectedContext: "Free cancellation is allowed up to 24 hours before pickup through the mobile app.").Value;

        var defaultEvaluator = new SemanticSimilarityEvaluator(_embeddings);
        Assert.False(defaultEvaluator.CanEvaluate(testCase));

        var enabledEvaluator = new SemanticSimilarityEvaluator(
            _embeddings,
            Options.Create(new SemanticSimilarityOptions { Enabled = true, MinSimilarity = 0.55 }));

        Assert.True(enabledEvaluator.CanEvaluate(testCase));

        var goodVerdict = await enabledEvaluator.EvaluateAsync(
            testCase,
            """{"answer":"You can cancel free up to 24 hours before pickup via the mobile app."}""");
        Assert.True(goodVerdict.Passed, goodVerdict.Reason);

        var badVerdict = await enabledEvaluator.EvaluateAsync(
            testCase,
            """{"answer":"Bananas and tropical smoothie recipes with cinnamon."}""");
        Assert.False(badVerdict.Passed, badVerdict.Reason);

        var emptyVerdict = await enabledEvaluator.EvaluateAsync(testCase, "   ");
        Assert.False(emptyVerdict.Passed);
    }

    [Fact]
    public async Task HybridRetriever_RanksRelevantChunksTop1_AcrossModes()
    {
        var corpus = RagCorpusCatalog.BuiltInChunks;

        var cancelHybrid = await HybridRetriever.SearchAsync(
            "How do I cancel my reservation without paying a fee?",
            corpus,
            _embeddings,
            topK: 3,
            mode: RagRetrievalMode.Hybrid,
            expectedChunkIds: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "KB-01" });

        Assert.Equal(3, cancelHybrid.Count);
        Assert.Equal("KB-01", cancelHybrid[0].ChunkId);
        Assert.True(cancelHybrid[0].IsExpectedRelevant);
        Assert.True(cancelHybrid[0].RrfScore > 0);

        var depositDense = await HybridRetriever.SearchAsync(
            "What security deposit hold is required on a credit card?",
            corpus,
            _embeddings,
            topK: 2,
            mode: RagRetrievalMode.Dense);

        Assert.Equal("KB-03", depositDense[0].ChunkId);

        var fuelSparse = await HybridRetriever.SearchAsync(
            "full-to-full fuel policy refueling charge",
            corpus,
            _embeddings,
            topK: 2,
            mode: RagRetrievalMode.Sparse);

        Assert.Equal("KB-05", fuelSparse[0].ChunkId);
    }

    [Fact]
    public async Task RagDiagnosticService_HealthyDemoSuite_PassesAllFourScenarios()
    {
        var service = new RagDiagnosticService(_embeddings);

        var suite = await service.RunDemoSuiteAsync(simulateDegraded: false, retrievalMode: "Hybrid", topK: 3);

        Assert.Equal(4, suite.TotalScenarios);
        Assert.Equal(4, suite.HealthyCount);
        Assert.Equal(0, suite.RetrievalFailureCount);
        Assert.Equal(0, suite.GenerationHallucinationCount);
        Assert.Equal(0, suite.BothDegradedCount);
        Assert.True(suite.PassedSuiteGate);
        Assert.All(suite.Scenarios, s => Assert.Equal("Healthy", s.Result.Diagnosis));
    }

    [Fact]
    public async Task RagDiagnosticService_DegradedDemoSuite_SeparatesRetrievalFailuresFromHallucinations()
    {
        var service = new RagDiagnosticService(_embeddings);

        var suite = await service.RunDemoSuiteAsync(simulateDegraded: true, retrievalMode: "Hybrid", topK: 3);

        Assert.Equal(4, suite.TotalScenarios);
        Assert.False(suite.PassedSuiteGate);
        Assert.True(suite.GenerationHallucinationCount >= 2,
            $"Expected at least 2 GenerationHallucination cases, got {suite.GenerationHallucinationCount}.");
        Assert.True(suite.RetrievalFailureCount + suite.BothDegradedCount >= 1,
            "Expected missing-chunk scenario to trigger RetrievalFailure or BothDegraded.");

        var crossBorder = suite.Scenarios.Single(s => s.Code == "RAG-04");
        Assert.Equal(0.0, crossBorder.Result.ContextRecall);
        Assert.Contains(crossBorder.Result.Diagnosis, new[] { "RetrievalFailure", "BothDegraded" });
    }

    [Fact]
    public async Task RagDiagnosticService_ValidatesCommandBoundaries()
    {
        var service = new RagDiagnosticService(_embeddings);

        var emptyQuery = await service.DiagnoseAsync(new DiagnoseRagQueryCommand("", "answer"));
        Assert.True(emptyQuery.IsFailure);
        Assert.Equal("Rag.EmptyQuery", emptyQuery.Error.Code);

        var badTopK = await service.DiagnoseAsync(new DiagnoseRagQueryCommand("cancel", "answer", TopK: 25));
        Assert.True(badTopK.IsFailure);
        Assert.Equal("Rag.InvalidTopK", badTopK.Error.Code);

        var badMode = await service.DiagnoseAsync(new DiagnoseRagQueryCommand("cancel", "answer", RetrievalMode: "Quantum"));
        Assert.True(badMode.IsFailure);
        Assert.Equal("Rag.InvalidRetrievalMode", badMode.Error.Code);

        var oversizedChunk = await service.DiagnoseAsync(new DiagnoseRagQueryCommand(
            "cancel",
            "answer",
            CustomChunks: [new RagChunkDto("C1", "Title", "Cat", new string('x', 4_500))]));
        Assert.True(oversizedChunk.IsFailure);
        Assert.Equal("Rag.ChunkTooLarge", oversizedChunk.Error.Code);

        var duplicateId = await service.DiagnoseAsync(new DiagnoseRagQueryCommand(
            "cancel",
            "answer",
            CustomChunks:
            [
                new RagChunkDto("KB-1", "Title A", "Cat", "Content A"),
                new RagChunkDto("kb-1", "Title B", "Cat", "Content B")
            ]));
        Assert.True(duplicateId.IsFailure);
        Assert.Equal("Rag.DuplicateChunkId", duplicateId.Error.Code);
    }

    [Fact]
    public async Task HybridRetriever_SparseMode_SkipsEmbeddingClientEntirely()
    {
        var throwingClient = new ThrowingEmbeddingClient();
        var results = await HybridRetriever.SearchAsync(
            "full-to-full fuel policy refueling charge",
            RagCorpusCatalog.BuiltInChunks,
            throwingClient,
            topK: 2,
            mode: RagRetrievalMode.Sparse);

        Assert.Equal(2, results.Count);
        Assert.Equal("KB-05", results[0].ChunkId);
    }

    [Fact]
    public async Task GeminiEmbeddingClient_BatchEmbedContents_BatchesMultipleTextsInSingleRequest()
    {
        var requestCount = 0;
        Uri? capturedUri = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            requestCount++;
            capturedUri = req.RequestUri;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"embeddings":[{"values":[3.0,4.0]},{"values":[0.0,5.0]}]}""",
                    Encoding.UTF8,
                    "application/json")
            };
        });

        var factory = new SingleClientFactory(new HttpClient(handler));
        var geminiOpts = Options.Create(new GeminiOptions { ApiKey = "secret-batch-key", BaseUrl = "https://generativelanguage.googleapis.com/v1beta" });
        var embedOpts = Options.Create(new EmbeddingOptions { Provider = "Gemini", GeminiModel = "text-embedding-004", Dimensions = 512 });

        var client = new GeminiEmbeddingClient(factory, geminiOpts, embedOpts);
        var vectors = await client.EmbedBatchAsync(["first text", "second text"]);

        Assert.Equal(1, requestCount);
        Assert.Contains(":batchEmbedContents", capturedUri!.AbsoluteUri);
        Assert.Equal(2, vectors.Count);
        Assert.InRange(vectors[0][0], 0.599f, 0.601f);
        Assert.InRange(vectors[1][1], 0.999f, 1.001f);
    }

    [Fact]
    public void VectorMath_L2Normalize_IsPureAndHandlesNaN()
    {
        var original = new[] { 3.0f, 4.0f };
        var normalized = VectorMath.L2Normalize(original);
        Assert.Equal(3.0f, original[0]);
        Assert.InRange(normalized[0], 0.599f, 0.601f);

        var withNaN = VectorMath.L2Normalize(new[] { float.NaN, 1.0f });
        Assert.All(withNaN, v => Assert.Equal(0.0f, v));
    }

    [Fact]
    public async Task FailureClusteringService_GroupsSimilarFailuresDeterministically_AndHandlesPassingRuns()
    {
        var dataset = Dataset.Create("ClusterDataset", "Desc").Value;
        var tcCancel1 = TestCase.Create(dataset.Id, "How do I cancel my reservation before pickup?").Value;
        var tcCancel2 = TestCase.Create(dataset.Id, "Can I cancel my booking 24 hours before pickup?").Value;
        var tcDeposit = TestCase.Create(dataset.Id, "What credit card security deposit is required at pickup?").Value;
        var tcPass = TestCase.Create(dataset.Id, "What is the minimum driver age?").Value;

        var casesById = new Dictionary<Guid, TestCase>
        {
            [tcCancel1.Id] = tcCancel1,
            [tcCancel2.Id] = tcCancel2,
            [tcDeposit.Id] = tcDeposit,
            [tcPass.Id] = tcPass
        };

        var run = EvalRun.Create(dataset.Id, "fake-llm", "v2.0", "System").Value;
        var cancelVerdict = """[{"EvaluatorName":"LlmJudge","Passed":false,"Reason":"Hallucinated cancellation deadline as 72 hours instead of 24 hours."}]""";
        var depositVerdict = """[{"EvaluatorName":"ContainsExpected","Passed":false,"Reason":"Omitted required credit card security deposit hold amount."}]""";
        var passVerdict = """[{"EvaluatorName":"ValidJson","Passed":true,"Reason":"Valid JSON."}]""";

        run.Complete([
            new EvalCaseResult(run.Id, tcCancel1.Id, """{"answer":"Cancel 72 hours ahead."}""", false, 100, 20, 10, 0.001m, cancelVerdict),
            new EvalCaseResult(run.Id, tcCancel2.Id, """{"answer":"Cancel 72 hours ahead."}""", false, 110, 20, 10, 0.001m, cancelVerdict),
            new EvalCaseResult(run.Id, tcDeposit.Id, """{"answer":"Cash only, no card hold."}""", false, 95, 20, 10, 0.001m, depositVerdict),
            new EvalCaseResult(run.Id, tcPass.Id, """{"answer":"21 years old."}""", true, 90, 20, 10, 0.001m, passVerdict)
        ]);

        var report1 = await FailureClusteringService.ClusterInMemoryAsync(run, casesById, _embeddings, similarityThreshold: 0.45);
        var report2 = await FailureClusteringService.ClusterInMemoryAsync(run, casesById, _embeddings, similarityThreshold: 0.45);

        Assert.Equal(4, report1.TotalCases);
        Assert.Equal(3, report1.TotalFailedCases);
        Assert.Equal(2, report1.Clusters.Count);
        Assert.Equal(2, report1.Clusters[0].Count);
        Assert.Equal("LlmJudge", report1.Clusters[0].DominantEvaluator);
        Assert.Equal(1, report1.Clusters[1].Count);
        Assert.Equal("ContainsExpected", report1.Clusters[1].DominantEvaluator);
        Assert.Equal(report1.Clusters.Select(c => c.Label), report2.Clusters.Select(c => c.Label));

        // 100% passing run returns empty clusters
        var passingRun = EvalRun.Create(dataset.Id, "fake-llm", "v2.1", "System").Value;
        passingRun.Complete([
            new EvalCaseResult(passingRun.Id, tcPass.Id, """{"answer":"21"}""", true, 80, 10, 10, 0m, passVerdict)
        ]);
        var emptyReport = await FailureClusteringService.ClusterInMemoryAsync(passingRun, casesById, _embeddings);
        Assert.Equal(0, emptyReport.TotalFailedCases);
        Assert.Empty(emptyReport.Clusters);
    }

    [Fact]
    public async Task GeminiEmbeddingClient_UsesHeaderAuth_NormalizesVector_AndSanitizesErrors()
    {
        HttpRequestMessage? captured = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            captured = req;
            if (req.RequestUri!.AbsoluteUri.Contains("fail-error"))
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent("""{"error":{"status":"UNAUTHENTICATED","message":"Invalid API key secret-xyz-123"}}""", Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"embedding":{"values":[3.0,4.0,0.0]}}""", Encoding.UTF8, "application/json")
            };
        });

        var factory = new SingleClientFactory(new HttpClient(handler));
        var geminiOpts = Options.Create(new GeminiOptions { ApiKey = "secret-xyz-123", BaseUrl = "https://generativelanguage.googleapis.com/v1beta" });
        var embedOpts = Options.Create(new EmbeddingOptions { Provider = "Gemini", GeminiModel = "text-embedding-004" });

        var client = new GeminiEmbeddingClient(factory, geminiOpts, embedOpts);
        var vec = await client.EmbedAsync("hello world");

        Assert.NotNull(captured);
        Assert.True(captured!.Headers.TryGetValues("x-goog-api-key", out var headerValues));
        Assert.Equal("secret-xyz-123", headerValues.Single());
        Assert.DoesNotContain("secret-xyz-123", captured.RequestUri!.AbsoluteUri);
        Assert.Equal(3, vec.Length);
        Assert.InRange(vec[0], 0.599f, 0.601f);
        Assert.InRange(vec[1], 0.799f, 0.801f);

        // Error sanitization (never echoes API key)
        var failOpts = Options.Create(new GeminiOptions { ApiKey = "secret-xyz-123", BaseUrl = "https://generativelanguage.googleapis.com/v1beta/fail-error" });
        var failClient = new GeminiEmbeddingClient(factory, failOpts, embedOpts);
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => failClient.EmbedAsync("test"));
        Assert.Contains("UNAUTHENTICATED", ex.Message);
        Assert.DoesNotContain("secret-xyz-123", ex.Message);

        // Path traversal / invalid model rejected
        var badModelOpts = Options.Create(new EmbeddingOptions { Provider = "Gemini", GeminiModel = "text-embedding-../evil" });
        var badClient = new GeminiEmbeddingClient(factory, geminiOpts, badModelOpts);
        await Assert.ThrowsAsync<ArgumentException>(() => badClient.EmbedAsync("test"));
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class SingleClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class ThrowingEmbeddingClient : IEmbeddingClient
    {
        public string ProviderName => "Throwing";
        public int Dimensions => 32;
        public Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("EmbedAsync should not be called in Sparse mode.");
    }
}
