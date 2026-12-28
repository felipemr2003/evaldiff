namespace EvalDiff.Application.Rag;

public enum RagRetrievalMode
{
    Hybrid = 0,
    Dense = 1,
    Sparse = 2
}

public enum RagDiagnosisCategory
{
    Healthy = 0,
    RetrievalFailure = 1,
    GenerationHallucination = 2,
    BothDegraded = 3
}

public sealed record RagChunkDto(
    string Id,
    string Title,
    string Category,
    string Content);

public sealed record DiagnoseRagQueryCommand(
    string Query,
    string ActualAnswer,
    int TopK = 3,
    string RetrievalMode = "Hybrid",
    IReadOnlyList<string>? ExpectedChunkIds = null,
    IReadOnlyList<RagChunkDto>? CustomChunks = null,
    double MinRecallThreshold = 0.50,
    double MinFaithfulnessThreshold = 0.50,
    string? JudgeModel = null);

public sealed record RetrievedChunkScoreDto(
    string ChunkId,
    string Title,
    string Category,
    string ContentSnippet,
    double RrfScore,
    double DenseSimilarity,
    double SparseBm25Score,
    int DenseRank,
    int SparseRank,
    bool IsExpectedRelevant);

public sealed record RagDiagnosticResultDto(
    string Query,
    string RetrievalMode,
    string EmbeddingProvider,
    int TopK,
    int CorpusSize,
    double ContextRecall,
    double ContextPrecision,
    double GenerationFaithfulness,
    string Diagnosis,
    bool PassedRagGate,
    string RootCauseSummary,
    string Recommendation,
    string? JudgeVerdictReason,
    IReadOnlyList<RetrievedChunkScoreDto> RetrievedChunks);

public sealed record RagSuiteScenarioDto(
    string Code,
    string Title,
    RagDiagnosticResultDto Result);

public sealed record RagSuiteResultDto(
    string SuiteName,
    string RetrievalMode,
    string EmbeddingProvider,
    int TotalScenarios,
    int HealthyCount,
    int RetrievalFailureCount,
    int GenerationHallucinationCount,
    int BothDegradedCount,
    double AverageContextRecall,
    double AverageFaithfulness,
    bool PassedSuiteGate,
    IReadOnlyList<RagSuiteScenarioDto> Scenarios);

public interface IRagDiagnosticService
{
    IReadOnlyList<RagChunkDto> GetBuiltInCorpus();

    Task<EvalDiff.Domain.Common.Result<RagDiagnosticResultDto>> DiagnoseAsync(
        DiagnoseRagQueryCommand command,
        CancellationToken cancellationToken = default);

    Task<RagSuiteResultDto> RunDemoSuiteAsync(
        bool simulateDegraded = false,
        string retrievalMode = "Hybrid",
        int topK = 3,
        CancellationToken cancellationToken = default);
}
